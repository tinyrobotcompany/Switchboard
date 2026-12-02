namespace Switchboard.Domain.Sessions;

/// <summary>A sub-agent of a session: an Agent tool call or a workflow agent (PRD OBS-02).</summary>
public sealed class SubAgent : Activity
{
    internal SubAgent(string id) => Id = id;

    public string Id { get; }
    public string Description { get; private set; } = "";
    public string? AgentType { get; private set; }
    public string? ParentAgentId { get; private set; }
    public string? WorkflowRunId { get; private set; }
    public string? WorkflowPhase { get; private set; }
    public bool Finished { get; private set; }

    internal void Describe(SubAgentStarted started)
    {
        Description = started.Description;
        AgentType = started.AgentType;
        ParentAgentId = started.ParentAgentId;
        WorkflowRunId = started.WorkflowRunId;
        WorkflowPhase = started.WorkflowPhase;
        SetModel(started.Model);
    }

    internal void Finish()
    {
        Finished = true;
        ClearWork();
    }

    internal SubAgentSnapshot ToSnapshot() => new(
        Id, Description, AgentType, Model, ParentAgentId, WorkflowRunId, WorkflowPhase, ProjectDirectory, WorktreePath,
        GitBranch,
        StartedAt, LastActivityAt, Tokens, CurrentTool, LastMessage, Attention, Finished);
}
