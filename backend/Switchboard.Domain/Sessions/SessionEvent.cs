using System.Text.Json.Serialization;

namespace Switchboard.Domain.Sessions;

/// <summary>
/// One observation from a session log or hook. <see cref="AgentId"/> is null for the main session and set
/// for a sub-agent. <see cref="Raw"/> is the source line, kept so nothing is ever lost (PRD OBS-07).
/// </summary>
public sealed record SessionEvent
{
    public SessionEvent(string sessionId, string? agentId, DateTimeOffset? timestamp, string raw, EventPayload payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(payload);
        if (agentId is null && payload is SubAgentStarted or SubAgentFinished)
        {
            throw new ArgumentException($"{payload.GetType().Name} needs the sub-agent id.", nameof(agentId));
        }

        SessionId = sessionId;
        AgentId = agentId;
        Timestamp = timestamp;
        Raw = raw;
        Payload = payload;
    }

    public string SessionId { get; }
    public string? AgentId { get; }
    public DateTimeOffset? Timestamp { get; }
    public string Raw { get; }
    public EventPayload Payload { get; }
}

/// <summary>What an event says. The JSON <c>type</c> is the payload name in camel case.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SessionStarted), "sessionStarted")]
[JsonDerivedType(typeof(LocationChanged), "locationChanged")]
[JsonDerivedType(typeof(ModelChanged), "modelChanged")]
[JsonDerivedType(typeof(TitleChanged), "titleChanged")]
[JsonDerivedType(typeof(MessageAdded), "messageAdded")]
[JsonDerivedType(typeof(ToolCallStarted), "toolCallStarted")]
[JsonDerivedType(typeof(ToolCallFinished), "toolCallFinished")]
[JsonDerivedType(typeof(TokensUsed), "tokensUsed")]
[JsonDerivedType(typeof(SubAgentStarted), "subAgentStarted")]
[JsonDerivedType(typeof(SubAgentFinished), "subAgentFinished")]
[JsonDerivedType(typeof(AttentionRaised), "attentionRaised")]
[JsonDerivedType(typeof(ReportReceived), "reportReceived")]
[JsonDerivedType(typeof(PullRequestOpened), "pullRequestOpened")]
[JsonDerivedType(typeof(IgnoredLine), "ignoredLine")]
[JsonDerivedType(typeof(UnrecognisedLine), "unrecognisedLine")]
public abstract record EventPayload;

/// <summary>The session (or sub-agent) began in a working directory.</summary>
public sealed record SessionStarted(AgentKind Kind, string WorkingDirectory, string? GitBranch) : EventPayload;

/// <summary>The working directory or Git branch changed.</summary>
public sealed record LocationChanged(string WorkingDirectory, string? GitBranch) : EventPayload;

public sealed record ModelChanged(string Model) : EventPayload;

public sealed record TitleChanged(string Title) : EventPayload;

public sealed record MessageAdded(MessageRole Role, string Text) : EventPayload;

/// <summary>A tool call began. <see cref="Summary"/> is a short, readable form of its input.</summary>
public sealed record ToolCallStarted(string ToolCallId, string ToolName, string Summary) : EventPayload;

public sealed record ToolCallFinished(string ToolCallId, bool Failed) : EventPayload;

/// <summary>Tokens used since the previous report (an increment, never a running total).</summary>
public sealed record TokensUsed(TokenUsage Usage) : EventPayload;

/// <summary>A sub-agent was described. It may arrive after the sub-agent's first activity.</summary>
public sealed record SubAgentStarted(
    string Description,
    string? AgentType,
    string? Model,
    string? ParentAgentId,
    string? WorkflowRunId,
    string? WorkflowPhase) : EventPayload;

public sealed record SubAgentFinished : EventPayload;

public sealed record AttentionRaised(AttentionKind Kind, string? Detail) : EventPayload;

/// <summary>A return-format report, field by field and word for word (PRD OBS-05).</summary>
public sealed record ReportReceived(IReadOnlyList<ReportField> Fields) : EventPayload;

public sealed record PullRequestOpened(int Number, string Url) : EventPayload;

/// <summary>A known line type that Switchboard does not use.</summary>
public sealed record IgnoredLine(string LineType) : EventPayload;

/// <summary>A line the reader could not interpret. The raw line is kept (PRD OBS-07).</summary>
public sealed record UnrecognisedLine(string Reason) : EventPayload;
