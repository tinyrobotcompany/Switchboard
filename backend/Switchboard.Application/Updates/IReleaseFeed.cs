namespace Switchboard.Application.Updates;

/// <summary>Where the latest published release is read (GitHub's releases API).</summary>
public interface IReleaseFeed
{
    /// <summary>
    /// The latest full release, or null when the feed is offline, unreachable, refuses or answers something unreadable.
    /// Only the caller's own cancellation is thrown.
    /// </summary>
    Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken);
}
