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
        if (agentId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        }

        if (agentId is null && payload is SubAgentStarted or SubAgentFinished or SubAgentResumed)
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

/// <summary>What an event says. Every concrete payload type is one event type of the contract.</summary>
public abstract record EventPayload;

/// <summary>
/// The session (or sub-agent) began in a working directory. <see cref="Repository"/> is the main Git repository it
/// belongs to, when known; otherwise the project comes from the directory's path. <see cref="LaunchDirectory"/> is the
/// folder the agent was started in, where it must run again to resume the session; by default the working directory.
/// </summary>
public sealed record SessionStarted(
    AgentKind Kind, string WorkingDirectory, string? GitBranch, string? Repository = null, string? LaunchDirectory = null) : EventPayload
{
    public AgentKind Kind { get; } = Guard.Defined(Kind, nameof(Kind));
    public string WorkingDirectory { get; } = Guard.Text(WorkingDirectory, nameof(WorkingDirectory));
    public string? GitBranch { get; } = Guard.OptionalText(GitBranch, nameof(GitBranch));
    public string? Repository { get; } = Guard.OptionalText(Repository, nameof(Repository));
    public string LaunchDirectory { get; } = Guard.OptionalText(LaunchDirectory, nameof(LaunchDirectory)) ?? WorkingDirectory;
}

/// <summary>The working directory or Git branch changed; <see cref="Repository"/> as in <see cref="SessionStarted"/>.</summary>
public sealed record LocationChanged(string WorkingDirectory, string? GitBranch, string? Repository = null) : EventPayload
{
    public string WorkingDirectory { get; } = Guard.Text(WorkingDirectory, nameof(WorkingDirectory));
    public string? GitBranch { get; } = Guard.OptionalText(GitBranch, nameof(GitBranch));
    public string? Repository { get; } = Guard.OptionalText(Repository, nameof(Repository));
}

public sealed record ModelChanged(string Model) : EventPayload
{
    public string Model { get; } = Guard.Text(Model, nameof(Model));
}

public sealed record TitleChanged(string Title) : EventPayload
{
    public string Title { get; } = Guard.Text(Title, nameof(Title));
}

/// <summary>A message. Its text may be empty, as logs sometimes record.</summary>
public sealed record MessageAdded(MessageRole Role, string Text) : EventPayload
{
    public MessageRole Role { get; } = Guard.Defined(Role, nameof(Role));
    public string Text { get; } = Guard.NotNull(Text, nameof(Text));
}

/// <summary>A tool call began. <see cref="Summary"/> is a short, readable form of its input.</summary>
public sealed record ToolCallStarted(string ToolCallId, string ToolName, string Summary) : EventPayload
{
    public string ToolCallId { get; } = Guard.Text(ToolCallId, nameof(ToolCallId));
    public string ToolName { get; } = Guard.Text(ToolName, nameof(ToolName));
    public string Summary { get; } = Guard.NotNull(Summary, nameof(Summary));
}

public sealed record ToolCallFinished(string ToolCallId, bool Failed) : EventPayload
{
    public string ToolCallId { get; } = Guard.Text(ToolCallId, nameof(ToolCallId));
}

/// <summary>Tokens used since the previous report (an increment, never a running total).</summary>
public sealed record TokensUsed(TokenUsage Usage) : EventPayload
{
    public TokenUsage Usage { get; } = Usage ?? throw new ArgumentNullException(nameof(Usage));
}

/// <summary>A sub-agent was described. It may arrive after the sub-agent's first activity.</summary>
public sealed record SubAgentStarted(
    string Description,
    string? AgentType,
    string? Model,
    string? ParentAgentId,
    string? WorkflowRunId,
    string? WorkflowPhase,
    string? WorkflowName = null) : EventPayload
{
    public string Description { get; } = Guard.NotNull(Description, nameof(Description));
    public string? AgentType { get; } = Guard.OptionalText(AgentType, nameof(AgentType));
    public string? Model { get; } = Guard.OptionalText(Model, nameof(Model));
    public string? ParentAgentId { get; } = Guard.OptionalText(ParentAgentId, nameof(ParentAgentId));
    public string? WorkflowRunId { get; } = Guard.OptionalText(WorkflowRunId, nameof(WorkflowRunId));
    public string? WorkflowPhase { get; } = Guard.OptionalText(WorkflowPhase, nameof(WorkflowPhase));
    public string? WorkflowName { get; } = Guard.OptionalText(WorkflowName, nameof(WorkflowName));
}

public sealed record SubAgentFinished : EventPayload;

public sealed record AttentionRaised(AttentionKind Kind, string? Detail) : EventPayload
{
    public AttentionKind Kind { get; } = Guard.Defined(Kind, nameof(Kind));
}

/// <summary>A return-format report, field by field and word for word (PRD OBS-05).</summary>
public sealed record ReportReceived(IReadOnlyList<ReportField> Fields) : EventPayload
{
    public IReadOnlyList<ReportField> Fields { get; } = Fields is null
        ? throw new ArgumentNullException(nameof(Fields))
        : Fields.Contains(null!) ? throw new ArgumentException("A report field is missing.", nameof(Fields)) : [.. Fields];
}

public sealed record PullRequestOpened(int Number, string Url) : EventPayload
{
    public int Number { get; } = Number > 0 ? Number : throw new ArgumentOutOfRangeException(nameof(Number), Number, "PR numbers start at 1.");
    public string Url { get; } = Guard.Text(Url, nameof(Url));
}

/// <summary>A known line type that Switchboard does not use.</summary>
public sealed record IgnoredLine(string LineType) : EventPayload
{
    public string LineType { get; } = Guard.Text(LineType, nameof(LineType));
}

/// <summary>A line the reader could not interpret. The raw line is kept (PRD OBS-07).</summary>
public sealed record UnrecognisedLine(string Reason) : EventPayload
{
    public string Reason { get; } = Guard.Text(Reason, nameof(Reason));
}

/// <summary>
/// What the agent's screen shows, read from it (ADR-0008): the approval it asks for, and what it shows it is doing
/// ("Waiting for 1 dynamic workflow to finish"); each null when none is shown.
/// Kind says what the screen waits for: an approval (the default), a workflow launch, a question for Simon, or the Large
/// workflow notice (issue #49).
/// </summary>
public sealed record ScreenRead(string? Question, string? Activity, AttentionKind Kind = AttentionKind.PermissionPrompt) : EventPayload
{
    public AttentionKind Kind { get; } = Guard.Defined(Kind, nameof(Kind));
}

/// <summary>A shell continues independently of the agent's foreground turn.</summary>
public sealed record BackgroundShellStarted(string Id, string Command) : EventPayload;
public sealed record BackgroundShellFinished(string Id) : EventPayload;
public sealed record BackgroundShell(string Id, string Command);

/// <summary>A child begins another turn after completing an earlier task.</summary>
public sealed record SubAgentResumed : EventPayload;
