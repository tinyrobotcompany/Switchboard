using Switchboard.Application.Updates;

namespace Switchboard.Application.Tests.Updates;

/// <summary>
/// The update notice (Simon, 2026-12-09): an installed Switchboard asks GitHub for the latest release each time it starts,
/// then at most once a day while it runs, and says when a newer one exists. ADR-0004 rule 8 records this one outbound call.
/// </summary>
public sealed class UpdateCheckerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);
    private static readonly ReleaseVersion Installed = new(0, 23, 1);

    private readonly FakeFeed feed = new();
    private readonly MemoryStore store = new();
    private readonly ManualClock clock = new(Start);

    private UpdateChecker Checker(ReleaseVersion? installed = null) => new(installed ?? Installed, feed, store, clock);

    [Fact]
    public async Task A_newer_release_is_offered()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);

        var status = await Checker().StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", "0.24.0", Available: true), status);
    }

    [Fact]
    public async Task The_same_or_an_older_release_is_not()
    {
        feed.Latest = Installed;
        Assert.False((await Checker().StatusAsync(CancellationToken.None)).Available);

        clock.Advance(TimeSpan.FromDays(1));
        feed.Latest = new ReleaseVersion(0, 22, 9);
        Assert.False((await Checker().StatusAsync(CancellationToken.None)).Available);
    }

    [Fact]
    public async Task GitHub_is_asked_at_most_once_a_day()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        var checker = Checker();

        await checker.StatusAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(23.9));
        var later = await checker.StatusAsync(CancellationToken.None);

        Assert.Equal(1, feed.Calls);
        Assert.True(later.Available); // The day's answer is kept.

        clock.Advance(TimeSpan.FromHours(0.1));
        await checker.StatusAsync(CancellationToken.None);
        Assert.Equal(2, feed.Calls);
    }

    [Fact]
    public async Task Each_start_asks_again_so_a_release_from_earlier_today_is_offered()
    {
        // Simon (2026-12-09): 0.25.0 came out hours after the morning check and stayed hidden until the next day.
        feed.Latest = new ReleaseVersion(0, 24, 0);
        await Checker().StatusAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(2));
        feed.Latest = new ReleaseVersion(0, 25, 0);

        var afterRestart = await Checker().StatusAsync(CancellationToken.None); // A new checker, as at a new start.

        Assert.Equal(2, feed.Calls);
        Assert.Equal(new UpdateStatus("0.23.1", "0.25.0", Available: true), afterRestart);
    }

    [Fact]
    public async Task Offline_at_start_still_offers_the_last_release_seen()
    {
        store.Record = new UpdateCheckRecord(Start.AddHours(-3), "0.24.0");
        feed.Latest = null; // Offline.

        var status = await Checker().StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", "0.24.0", Available: true), status);
        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task A_failed_check_counts_for_the_day_and_keeps_the_last_known_release()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        var checker = Checker();
        await checker.StatusAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(1));
        feed.Latest = null; // The feed's contract: offline, refused or unreadable all answer null.

        var offline = await checker.StatusAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(1));
        await checker.StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", "0.24.0", Available: true), offline);
        Assert.Equal(2, feed.Calls); // Offline does not mean asking on every page load.
    }

    [Fact]
    public async Task A_check_that_cannot_be_saved_still_answers_and_still_counts_for_the_day()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        store.Keeps = false; // The state directory cannot be written.
        var checker = Checker();

        var first = await checker.StatusAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(1));
        var later = await checker.StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", "0.24.0", Available: true), first);
        Assert.Equal(first, later);
        Assert.Equal(1, feed.Calls); // Remembered while Switchboard runs, so page loads do not ask GitHub again.
    }

    [Fact]
    public async Task A_check_remembered_this_run_wins_over_an_older_saved_one()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        var checker = Checker();
        await checker.StatusAsync(CancellationToken.None);
        store.Record = new UpdateCheckRecord(Start.AddDays(-5), "0.20.0"); // An old file put back underneath.

        clock.Advance(TimeSpan.FromHours(1));
        var status = await checker.StatusAsync(CancellationToken.None);

        Assert.Equal(1, feed.Calls);
        Assert.Equal("0.24.0", status.Latest);
    }

    [Fact]
    public async Task An_unreadable_answer_offers_nothing()
    {
        feed.Latest = null;

        var status = await Checker().StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", null, Available: false), status);
    }

    [Fact]
    public async Task A_stored_check_from_the_future_is_not_trusted()
    {
        store.Record = new UpdateCheckRecord(Start.AddDays(3), "9.9.9"); // The clock was moved back.

        await Checker().StatusAsync(CancellationToken.None);

        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task A_stored_check_from_the_future_is_not_offered_when_GitHub_cannot_answer()
    {
        store.Record = new UpdateCheckRecord(Start.AddDays(3), "9.9.9");
        feed.Latest = null; // Offline.

        var status = await Checker().StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus("0.23.1", null, Available: false), status);
        Assert.Equal(new UpdateCheckRecord(Start, null), store.Record); // Nor is it saved again as if it were today's.
    }

    [Fact]
    public async Task A_page_that_goes_away_mid_check_does_not_use_up_the_day()
    {
        using var leaving = new CancellationTokenSource();
        feed.Gate = new TaskCompletionSource();
        var check = Checker().StatusAsync(leaving.Token);
        leaving.Cancel();
        feed.Gate.SetException(new TaskCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.Null(store.Record);
    }

    [Fact]
    public async Task Without_an_installed_version_nothing_is_asked()
    {
        // Run from source (no packaged version) or with Switchboard__UpdateCheck=false.
        var status = await new UpdateChecker(null, feed, store, clock).StatusAsync(CancellationToken.None);

        Assert.Equal(new UpdateStatus(null, null, Available: false), status);
        Assert.Equal(0, feed.Calls);
        Assert.Null(store.Record);
    }

    [Fact]
    public async Task Pages_asking_together_cause_one_call()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        feed.Gate = new TaskCompletionSource();
        var checker = Checker();

        var first = checker.StatusAsync(CancellationToken.None);
        var second = checker.StatusAsync(CancellationToken.None);
        feed.Gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, feed.Calls);
    }

    private sealed class FakeFeed : IReleaseFeed
    {
        public ReleaseVersion? Latest { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public int Calls { get; private set; }

        public async Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (Gate is not null)
            {
                await Gate.Task;
            }

            return Latest;
        }
    }

    private sealed class MemoryStore : IUpdateCheckStore
    {
        public UpdateCheckRecord? Record { get; set; }

        public bool Keeps { get; set; } = true;

        public UpdateCheckRecord? Read() => Record;

        public bool TryWrite(UpdateCheckRecord record)
        {
            if (Keeps)
            {
                Record = record;
            }

            return Keeps;
        }
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset now = now;

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }
}
