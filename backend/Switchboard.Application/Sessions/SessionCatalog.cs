using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>
/// Every known session, built from the events delivered to it. Safe to use from several threads: one lock
/// guards the sessions, because a <see cref="Session"/> itself is not thread-safe and applying an event is
/// short.
/// </summary>
public sealed class SessionCatalog : ISessionEventSink
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);

    public void Receive(SessionEvent sessionEvent)
    {
        ArgumentNullException.ThrowIfNull(sessionEvent);
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionEvent.SessionId, out var session))
            {
                session = new Session(sessionEvent.SessionId);
                sessions.Add(session.Id, session);
            }

            session.Apply(sessionEvent);
        }
    }

    public void Replace(string sessionId)
    {
        var empty = new Session(sessionId);
        lock (gate)
        {
            sessions[sessionId] = empty;
        }
    }

    /// <summary>The current state of every session, ordered by id. Later events do not change it.</summary>
    public IReadOnlyList<SessionSnapshot> Snapshot()
    {
        lock (gate)
        {
            return [.. sessions.Values.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => s.ToSnapshot())];
        }
    }
}
