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
    public string? WorkflowName { get; private set; }
    public bool Finished { get; private set; }

    /// <summary>When it was last said to have finished, by its own log or its parent's.</summary>
    public DateTimeOffset? FinishedAt { get; private set; }

    internal void Describe(SubAgentStarted started)
    {
        Description = started.Description;
        AgentType = started.AgentType;
        ParentAgentId = started.ParentAgentId;
        WorkflowRunId = started.WorkflowRunId;
        WorkflowPhase = started.WorkflowPhase;
        WorkflowName = started.WorkflowName;
        SetModel(started.Model);
    }

    internal void Finish(DateTimeOffset? at)
    {
        Finished = true;
        FinishedAt = at > FinishedAt || FinishedAt is null ? at : FinishedAt;
        ClearWork();
    }

    /// <summary>
    /// Work seen after its end only when it started later: a sub-agent sent another task (SendMessage). Work from
    /// before its end, read after it (its own file is read after its parent's log), is over.
    /// </summary>
    internal void StartsTool(DateTimeOffset? at)
    {
        if (Finished && at > FinishedAt)
        {
            Finished = false;
        }
    }

    /// <summary>A new sub-agent with the same id that knows only when it finished.</summary>
    internal SubAgent Forgotten()
    {
        var forgotten = new SubAgent(Id);
        forgotten.Finish(FinishedAt);
        return forgotten;
    }

    internal void KeepFinished()
    {
        if (Finished)
        {
            ClearWork();
        }
    }

    internal SubAgentSnapshot ToSnapshot() => new(
        Id, Shown.Text(Description), AgentType, Model, ParentAgentId, WorkflowRunId, WorkflowPhase, WorkflowName, ProjectDirectory,
        WorktreePath, GitBranch, StartedAt, LastActivityAt, Tokens, Shown.Of(CurrentTool), Shown.Of(LastMessage), Shown.Of(Attention),
        Finished);
}
