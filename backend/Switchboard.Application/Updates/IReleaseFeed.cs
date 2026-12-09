namespace Switchboard.Application.Updates;

/// <summary>Where the latest published release is read (GitHub's releases API). Null when the answer is unreadable.</summary>
public interface IReleaseFeed
{
    Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken);
}
