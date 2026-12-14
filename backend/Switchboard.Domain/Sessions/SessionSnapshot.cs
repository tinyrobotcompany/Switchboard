namespace Switchboard.Domain.Sessions;

/// <summary>The browser-facing view of a session (docs/contracts/session-model.md).</summary>
public sealed record SessionSnapshot(
    string Id,
    AgentKind? Kind,
    string? Title,
    string? ProjectDirectory,
    string? WorktreePath,
    string? GitBranch,
    string? Model,
    DateTimeOffset? StartedAt,
    DateTimeOffset? LastActivityAt,
    TokenUsage Tokens,
    TokenUsage TotalTokens,
    CurrentTool? CurrentTool,
    LastMessage? LastMessage,
    Attention? Attention,
    bool NeedsAttention,
    IReadOnlyList<SubAgentSnapshot> Agents,
    IReadOnlyList<Report> Reports,
    IReadOnlyList<PullRequest> PullRequests,
    DiagnosticsSnapshot Diagnostics,
    string? ScreenActivity,
    IReadOnlyList<BackgroundShell>? BackgroundShells = null);

public sealed record SubAgentSnapshot(
    string Id,
    string Description,
    string? AgentType,
    string? Model,
    string? ParentAgentId,
    string? WorkflowRunId,
    string? WorkflowPhase,
    string? WorkflowName,
    string? ProjectDirectory,
    string? WorktreePath,
    string? GitBranch,
    DateTimeOffset? StartedAt,
    DateTimeOffset? LastActivityAt,
    TokenUsage Tokens,
    CurrentTool? CurrentTool,
    LastMessage? LastMessage,
    Attention? Attention,
    bool Finished);

public sealed record DiagnosticsSnapshot(int Ignored, int Unrecognised, IReadOnlyList<UnrecognisedEntry> RecentUnrecognised);
