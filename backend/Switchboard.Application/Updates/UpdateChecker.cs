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
        var last = store.Read();
        ReleaseVersion.TryParse(last?.Latest, out var known);
        // A check stamped in the future (the clock moved back) is not trusted, so it cannot silence checks for long.
        if (last is not null && last.CheckedAt <= now && now - last.CheckedAt < Interval)
        {
            return known;
        }

        ReleaseVersion? latest;
        try
        {
            latest = await feed.LatestAsync(cancellationToken) ?? known;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && failure is HttpRequestException or TaskCanceledException or IOException)
        {
            latest = known; // Offline or GitHub unreachable: no notice, no error, and no new attempt until tomorrow.
        }

        store.Write(new UpdateCheckRecord(now, latest?.ToString()));
        return latest;
    }
}
