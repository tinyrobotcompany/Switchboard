namespace Switchboard.Application.Updates;

/// <summary>What the page shows: the installed version, the latest release known, and whether it is newer.</summary>
public sealed record UpdateStatus(string? Current, string? Latest, bool Available);

/// <summary>
/// The update notice (Simon, 2026-12-09; ADR-0004 rule 8): asks the release feed at most once a day, counting
/// restarts and failed attempts, and compares the answer with the installed version. Without an installed version
/// (run from source, or the check turned off) it asks nothing.
/// </summary>
public sealed class UpdateChecker(ReleaseVersion? installed, IReleaseFeed feed, IUpdateCheckStore store, TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly SemaphoreSlim checking = new(1, 1);

    /// <summary>The last check of this run, so the limit holds even when the store cannot keep it.</summary>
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
        var last = Newest(remembered, store.Read());
        ReleaseVersion.TryParse(last?.Latest, out var known);
        // A check stamped in the future (the clock moved back) is not trusted, so it cannot silence checks for long.
        if (last is not null && last.CheckedAt <= now && now - last.CheckedAt < Interval)
        {
            return known;
        }

        // Offline or GitHub unreachable answers null: no notice, no error, and no new attempt until tomorrow.
        var latest = await feed.LatestAsync(cancellationToken) ?? known;
        remembered = new UpdateCheckRecord(now, latest?.ToString());
        store.TryWrite(remembered); // Not kept means only that a restart may ask once more today.
        return latest;
    }

    private static UpdateCheckRecord? Newest(UpdateCheckRecord? first, UpdateCheckRecord? second) =>
        first is null ? second : second is null || first.CheckedAt >= second.CheckedAt ? first : second;
}
