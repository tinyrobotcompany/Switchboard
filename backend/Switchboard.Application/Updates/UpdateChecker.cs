namespace Switchboard.Application.Updates;

/// <summary>What the page shows: the installed version, the latest release known, and whether it is newer.</summary>
public sealed record UpdateStatus(string? Current, string? Latest, bool Available);

/// <summary>
/// The update notice (Simon, 2026-12-09; ADR-0004 rule 8): asks the release feed each time Switchboard starts, then at
/// most once a day while it runs, counting failed attempts, and compares the answer with the installed version. The
/// saved check only supplies the last release seen when the feed cannot answer. Without an installed version (run from
/// source, or the check turned off) it asks nothing.
/// </summary>
public sealed class UpdateChecker(ReleaseVersion? installed, IReleaseFeed feed, IUpdateCheckStore store, TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly SemaphoreSlim checking = new(1, 1);

    /// <summary>The last check of this run: the once-a-day limit counts from it.</summary>
    private UpdateCheckRecord? remembered;

    public async Task<UpdateStatus> StatusAsync(CancellationToken cancellationToken)
    {
        if (installed is null)
        {
            return new UpdateStatus(null, null, Available: false);
        }

        await checking.WaitAsync(cancellationToken);
        try
        {
            var latest = await LatestAsync(cancellationToken);
            var available = latest is not null && latest.CompareTo(installed) > 0;
            return new UpdateStatus(installed.ToString(), latest?.ToString(), available);
        }
        finally
        {
            checking.Release();
        }
    }

    private async Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // A check stamped in the future (the clock moved back, or a bad file) is not trusted at all: it neither silences
        // checks nor supplies a release to offer.
        var thisRun = TrustedAt(remembered, now);
        ReleaseVersion.TryParse(Newest(thisRun, TrustedAt(store.Read(), now))?.Latest, out var known);
        if (thisRun is not null && now - thisRun.CheckedAt < Interval)
        {
            return known;
        }

        // Offline or GitHub unreachable answers null: the last release seen, no error, and no new attempt this run until
        // tomorrow.
        var latest = await feed.LatestAsync(cancellationToken) ?? known;
        remembered = new UpdateCheckRecord(now, latest?.ToString());
        store.TryWrite(remembered); // Not kept means only that a start while offline has no release to fall back on.
        return latest;
    }

    private static UpdateCheckRecord? TrustedAt(UpdateCheckRecord? record, DateTimeOffset now) =>
        record is not null && record.CheckedAt <= now ? record : null;

    private static UpdateCheckRecord? Newest(UpdateCheckRecord? first, UpdateCheckRecord? second) =>
        first is null ? second : second is null || first.CheckedAt >= second.CheckedAt ? first : second;
}
