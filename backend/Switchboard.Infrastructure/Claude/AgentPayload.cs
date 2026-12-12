using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// What a line of the parent's log says about one of its sub-agents, such as its end (issue #30). The reader turns
/// it into an event of that sub-agent; it never leaves the reader.
/// </summary>
internal sealed record AgentPayload(string AgentId, EventPayload Payload) : EventPayload;
