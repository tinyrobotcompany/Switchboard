using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>
/// Where session log followers deliver what they read. Implementations must accept calls from several
/// threads at once.
/// </summary>
public interface ISessionEventSink
{
    /// <summary>Applies one event to its session, creating the session on its first event.</summary>
    void Receive(SessionEvent sessionEvent);

    /// <summary>
    /// Starts the session again from nothing, because its log is being read again from the start (for
    /// example after the file was truncated or replaced).
    /// </summary>
    void Replace(string sessionId);

    /// <summary>
    /// Starts one sub-agent of the session again from nothing, because its own log is being read again from the
    /// start. The session and its other sub-agents stay.
    /// </summary>
    void ReplaceAgent(string sessionId, string agentId);
}
