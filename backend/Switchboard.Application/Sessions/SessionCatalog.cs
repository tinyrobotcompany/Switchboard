using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>
/// Every known session, built from the events delivered to it. Safe to use from several threads: one lock
/// guards the sessions, because a <see cref="Session"/> itself is not thread-safe and applying an event is
/// short.
/// </summary>
/// <remarks>
/// Every change gets the next version number, and each session keeps the version of its last change. A reader
/// that remembers the last version it saw asks for <see cref="ChangesSince"/> and gets each session changed after
/// it once, in its latest state: nothing is lost and nothing older is repeated, without a buffer of past events.
/// </remarks>
public sealed class SessionCatalog : ISessionEventSink
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> sessions = new(StringComparer.Ordinal);
    private long version;
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Receive(SessionEvent sessionEvent)
    {
        ArgumentNullException.ThrowIfNull(sessionEvent);
        TaskCompletionSource waiting;
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionEvent.SessionId, out var entry))
            {
                entry = new Entry(new Session(sessionEvent.SessionId));
                sessions.Add(sessionEvent.SessionId, entry);
            }

            entry.Session.Apply(sessionEvent);
            waiting = MarkChanged(entry);
        }

        waiting.SetResult();
    }

    /// <summary>Its sub-agents stay: they are read from their own files, which are not read again.</summary>
    public void Replace(string sessionId)
    {
        TaskCompletionSource waiting;
        lock (gate)
        {
            var entry = new Entry(sessions.TryGetValue(sessionId, out var old) ? old.Session.Restarted() : new Session(sessionId));
            sessions[sessionId] = entry;
            waiting = MarkChanged(entry);
        }

        waiting.SetResult();
    }

    public void ReplaceAgent(string sessionId, string agentId)
    {
        TaskCompletionSource waiting;
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out var entry))
            {
                return;
            }

            entry.Session.ForgetAgent(agentId);
            waiting = MarkChanged(entry);
        }

        waiting.SetResult();
    }

    /// <summary>The current state of every session, ordered by id. Later events do not change it.</summary>
    public IReadOnlyList<SessionSnapshot> Snapshot()
    {
        lock (gate)
        {
            return [.. sessions.Values.OrderBy(e => e.Session.Id, StringComparer.Ordinal).Select(e => e.Session.ToSnapshot())];
        }
    }

    // Kept inside the application assembly: raw commands must never become API/display data.
    internal string? UniqueBackgroundShellCommand(string sessionId, string taskId)
    {
        lock (gate)
        {
            return sessions.GetValueOrDefault(sessionId)?.Session.UniqueBackgroundShellCommand(taskId);
        }
    }

    /// <summary>Which agent ran the session and the folder it was started in, or null when either is not known.</summary>
    public SessionLaunch? LaunchOf(string sessionId)
    {
        lock (gate)
        {
            return sessions.TryGetValue(sessionId, out var entry) && entry.Session is { Kind: { } kind, LaunchDirectory: { } folder }
                ? new SessionLaunch(kind, folder)
                : null;
        }
    }

    /// <summary>Every session whose agent and start folder are known.</summary>
    public IReadOnlyList<KnownLaunch> Launches()
    {
        lock (gate)
        {
            return [.. sessions.Values
                .Select(e => e.Session)
                .Where(s => s.Kind is not null && s.LaunchDirectory is not null)
                .Select(s => new KnownLaunch(s.Id, s.Kind!.Value, s.LaunchDirectory!, s.StartedAt))];
        }
    }

    /// <summary>A session's recent conversation, oldest first, or null for a session the catalog does not hold (issue #39).</summary>
    public IReadOnlyList<RecentMessage>? MessagesOf(string sessionId)
    {
        lock (gate)
        {
            return sessions.TryGetValue(sessionId, out var entry) ? [.. entry.Session.ShownMessages()] : null;
        }
    }

    /// <summary>The version of the latest change; 0 before the first.</summary>
    public long Version
    {
        get
        {
            lock (gate)
            {
                return version;
            }
        }
    }

    /// <summary>The sessions changed after <paramref name="since"/>, in change order, and the current version.</summary>
    public CatalogChanges ChangesSince(long since)
    {
        lock (gate)
        {
            return new CatalogChanges(
                version,
                [.. sessions.Values.Where(e => e.Version > since).OrderBy(e => e.Version).Select(e => new SessionChange(e.Version, e.Session.ToSnapshot()))]);
        }
    }

    /// <summary>Completes once the catalog is past <paramref name="since"/>; at once if it already is.</summary>
    public Task WaitForChangeAsync(long since, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return version > since ? Task.CompletedTask : changed.Task.WaitAsync(cancellationToken);
        }
    }

    /// <returns>The waiters to release once the lock is left.</returns>
    private TaskCompletionSource MarkChanged(Entry entry)
    {
        entry.Version = ++version;
        var waiting = changed;
        changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return waiting;
    }

    private sealed class Entry(Session session)
    {
        public Session Session { get; } = session;

        public long Version { get; set; }
    }
}
