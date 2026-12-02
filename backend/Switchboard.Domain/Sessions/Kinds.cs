namespace Switchboard.Domain.Sessions;

/// <summary>The coding agent that writes the session log.</summary>
public enum AgentKind
{
    ClaudeCode,
    Codex,
}

/// <summary>Who wrote a message.</summary>
public enum MessageRole
{
    User,
    Assistant,
}

/// <summary>Why a session or sub-agent is waiting (PRD OBS-06).</summary>
public enum AttentionKind
{
    PermissionPrompt,
    WorkflowLaunchPrompt,
    QuestionToSimon,
    LargeWorkflowWarning,
    Error,
    /// <summary>The turn finished and the agent is idle.</summary>
    Finished,
}
