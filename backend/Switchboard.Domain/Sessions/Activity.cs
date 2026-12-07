namespace Switchboard.Domain.Sessions;

/// <summary>What the main session and every sub-agent track in the same way.</summary>
public abstract class Activity
{
    private readonly List<(string Id, CurrentTool Tool)> runningTools = [];

    public string? ProjectDirectory { get; private set; }
    public string? WorktreePath { get; private set; }
    public string? GitBranch { get; private set; }
    public string? Model { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? LastActivityAt { get; private set; }
    public TokenUsage Tokens { get; private set; } = TokenUsage.Zero;
    public LastMessage? LastMessage { get; private set; }
    public Attention? Attention { get; private set; }
    public CurrentTool? CurrentTool => runningTools.Count == 0 ? null : runningTools[^1].Tool;

    internal void Touch(DateTimeOffset? timestamp)
    {
        if (timestamp is not { } time)
        {
            return;
        }

        StartedAt = StartedAt is { } start && start <= time ? start : time;
        LastActivityAt = LastActivityAt is { } last && last >= time ? last : time;
    }

    internal void SetModel(string? model) => Model = model ?? Model;

    internal void ClearWork()
    {
        runningTools.Clear();
        Attention = null;
    }

    /// <summary>Applies the payloads common to sessions and sub-agents; false when the payload is not one.</summary>
    internal bool ApplyCommon(EventPayload payload)
    {
        switch (payload)
        {
            case LocationChanged location:
                MoveTo(location.WorkingDirectory, location.GitBranch, location.Repository);
                return true;
            case ModelChanged model:
                Model = model.Model;
                return true;
            case MessageAdded message:
                LastMessage = new LastMessage(message.Role, message.Text);
                Attention = null;
                return true;
            case ToolCallStarted call:
                runningTools.Add((call.ToolCallId, new CurrentTool(call.ToolName, call.Summary)));
                Attention = null;
                return true;
            case ToolCallFinished call:
                runningTools.RemoveAll(t => t.Id == call.ToolCallId);
                Attention = null;
                return true;
            case TokensUsed tokens:
                Tokens = Tokens.Add(tokens.Usage);
                return true;
            case AttentionRaised attention:
                if (attention.Kind is AttentionKind.Finished or AttentionKind.Error)
                {
                    // The turn ended. A command interrupted by Simon never logs its output (Codex turn_aborted), so
                    // nothing is still running once the turn is over.
                    runningTools.Clear();
                }

                Attention = new Attention(attention.Kind, attention.Detail);
                return true;
            default:
                return false;
        }
    }

    internal void MoveTo(string workingDirectory, string? gitBranch, string? repository)
    {
        (ProjectDirectory, WorktreePath) = repository is null
            ? WorkingDirectory.Split(workingDirectory)
            : (repository, workingDirectory == repository ? null : workingDirectory);
        GitBranch = gitBranch;
    }
}
