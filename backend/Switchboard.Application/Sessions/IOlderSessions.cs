namespace Switchboard.Application.Sessions;

/// <summary>
/// Sessions older than the start-up window, which are only read when Simon asks for them (issue #72; PRD start-up
/// target). Each page is read newest first, and its sessions then follow live updates like recent ones.
/// </summary>
public interface IOlderSessions
{
    /// <summary>How many older sessions are not loaded yet.</summary>
    int Remaining { get; }

    /// <summary>
    /// Loads the <paramref name="count"/> newest older sessions not loaded yet. <paramref name="cancellationToken"/>
    /// stops a page still waiting for another; once a page has started reading, it finishes.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1.</exception>
    Task<OlderSessionsPage> LoadAsync(int count, CancellationToken cancellationToken);
}

/// <summary>How many older sessions a page loaded, and how many are still not loaded.</summary>
public sealed record OlderSessionsPage(int Loaded, int Remaining);
