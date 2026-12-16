using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Codex;

/// <summary>Reads a Codex child rollout as activity belonging to its parent, never as a second main session.</summary>
internal sealed class CodexSubAgentReader(string parentId, string agentId, string? parentAgentId = null)
{
    private readonly CodexRolloutReader reader = new(agentId);
    private string description = "Codex subagent";
    private string? model;

    public IReadOnlyList<SessionEvent> Read(string line)
    {
        var result = new List<SessionEvent>();
        foreach (var e in reader.Read(line))
        {
            if (e.Payload is ModelChanged changed) model = changed.Model;
            if (e.Payload is MessageAdded { Role: MessageRole.User } message) description = message.Text;
            if (e.Payload is SessionStarted or ModelChanged or MessageAdded { Role: MessageRole.User })
                result.Add(new SessionEvent(parentId, agentId, e.Timestamp, line,
                    new SubAgentStarted(description, "codex", model, parentAgentId, null, null)));
            var payload = e.Payload switch
            {
                AttentionRaised { Kind: AttentionKind.Finished } => (EventPayload)new SubAgentFinished(),
                IgnoredLine { LineType: "event_msg/task_started" } => new SubAgentResumed(),
                _ => e.Payload,
            };
            result.Add(new SessionEvent(parentId, agentId, e.Timestamp, line, payload));
        }
        return result;
    }
}
