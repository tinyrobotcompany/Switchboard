namespace Switchboard.Domain.Sessions;

/// <summary>
/// One Claude Code or Codex session, built only from the events applied to it (PRD OBS-04). It does no
/// I/O. Every event must belong to this session.
/// </summary>
public sealed class Session : Activity
{
    private readonly List<SubAgent> agents = [];
    private readonly Dictionary<string, BackgroundShell> backgroundShells = new(StringComparer.Ordinal);
    private readonly List<Report> reports = [];
    private readonly List<PullRequest> pullRequests = [];
    private readonly List<RecentMessage> recentMessages = [];

    /// <summary>How many of the session's own messages are kept for its details (issue #39).</summary>
    public const int RecentMessageLimit = 30;

    public Session(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
    }

    public string Id { get; }
    public AgentKind? Kind { get; private set; }
    public string? Title { get; private set; }
    /// <summary>The folder the agent was started in, where it must run again to resume this session.</summary>
    public string? LaunchDirectory { get; private set; }
    // Read-only views: state changes only through Apply.
    public IReadOnlyList<SubAgent> Agents => agents.AsReadOnly();
    public IReadOnlyList<Report> Reports => reports.AsReadOnly();
    public IReadOnlyList<PullRequest> PullRequests => pullRequests.AsReadOnly();

    /// <summary>Raw, unambiguous command for native control only. Display consumers must use ToSnapshot.</summary>
    public string? UniqueBackgroundShellCommand(string id)
    {
        var command = backgroundShells.GetValueOrDefault(id)?.Command;
        if (command is null) return null;
        var normalized = Words(command);
        return backgroundShells.Values.Count(s => Words(s.Command) == normalized) == 1 ? command : null;
    }

    private static string Words(string command) => string.Join(' ', command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The session's own last messages, oldest first; a sub-agent's are not part of it.</summary>
    public IReadOnlyList<RecentMessage> RecentMessages => recentMessages.AsReadOnly();

    /// <summary>The recent conversation as the browser is shown it, with secrets hidden (issue #108).</summary>
    public IReadOnlyList<RecentMessage> ShownMessages() => [.. recentMessages.Select(Shown.Of)];
    public Diagnostics Diagnostics { get; } = new();

    public TokenUsage TotalTokens => agents.Aggregate(Tokens, (sum, agent) => sum.Add(agent.Tokens));

    /// <summary>
    /// The session or a sub-agent waits for Simon for anything other than a finished turn. A finished turn stays in
    /// <see cref="Attention"/>, so it can be shown, but it does not need Simon (his decision of 2026-12-04).
    /// </summary>
    public bool NeedsAttention =>
        Waiting is { Kind: not AttentionKind.Finished } || agents.Any(a => a.Attention is { Kind: not AttentionKind.Finished });

    /// <summary>The approval the agent's screen shows (ADR-0008), or null.</summary>
    public string? ScreenPrompt { get; private set; }

    /// <summary>What the agent's screen shows it is doing (ADR-0008), background work included, or null.</summary>
    public string? ScreenActivity { get; private set; }

    /// <summary>
    /// What the session waits for: what its log says it waits for, else an approval on its screen, else its log's last
    /// word. Codex logs no approval, so its screen is the only sure sign of one (Simon, 2026-12-10).
    /// </summary>
    private Attention? Waiting => Attention is { Kind: not AttentionKind.Finished } || ScreenPrompt is null
        ? Attention
        : new Attention(screenPromptKind, ScreenPrompt);

    private AttentionKind screenPromptKind = AttentionKind.PermissionPrompt;

    public void Apply(SessionEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.SessionId != Id)
        {
            throw new ArgumentException($"Event for session {e.SessionId} applied to session {Id}.", nameof(e));
        }

        if (e.Payload is ScreenRead screen)
        {
            ScreenPrompt = screen.Question; // Read from the screen, not done by the agent: no activity.
            screenPromptKind = screen.Kind;
            ScreenActivity = screen.Activity;
            return;
        }

        // Shell lifecycle does not start a new turn or clear a question/finished reply.
        if (e.AgentId is null && e.Payload is BackgroundShellStarted shell)
        {
            backgroundShells[shell.Id] = new BackgroundShell(shell.Id, shell.Command);
            return;
        }
        if (e.AgentId is null && e.Payload is BackgroundShellFinished ended)
        {
            backgroundShells.Remove(ended.Id);
            return;
        }

        Touch(e.Timestamp);
        switch (e.Payload)
        {
            case IgnoredLine:
                Diagnostics.CountIgnored();
                return;
            case UnrecognisedLine line:
                Diagnostics.Keep(new UnrecognisedEntry(e.AgentId, e.Timestamp, line.Reason, e.Raw));
                return;
            case TitleChanged title:
                Title = title.Title;
                return;
            case PullRequestOpened pr:
                if (!pullRequests.Any(p => p.IsSameAs(pr.Url)))
                {
                    pullRequests.Add(new PullRequest(pr.Number, pr.Url));
                }

                return;
            case ReportReceived report:
                Keep(new Report(e.AgentId, e.Timestamp, report.Fields));
                if (e.AgentId is not null)
                {
                    AgentFor(e.AgentId).Touch(e.Timestamp);
                }

                return;
        }

        if (e.Payload is MessageAdded { Role: MessageRole.Assistant } written)
        {
            // An agent's return-format report, as it wrote it (issue #33).
            foreach (var fields in ReturnFormat.ReportsIn(written.Text))
            {
                Keep(new Report(e.AgentId, e.Timestamp, fields));
            }
        }

        if (e.AgentId is null)
        {
            if (e.Payload is MessageAdded message)
            {
                recentMessages.Add(new RecentMessage(message.Role, message.Text, e.Timestamp));
                if (recentMessages.Count > RecentMessageLimit)
                {
                    recentMessages.RemoveAt(0);
                }
            }

            ApplyToSession(e.Payload);
        }
        else
        {
            ApplyToAgent(AgentFor(e.AgentId), e);
        }
    }

    /// <summary>
    /// Keeps a report once: the same report quoted again, as the AiC shows an agent's report, is not another. It is the
    /// agent's, even when the AiC's copy was read first, as the main log is read before the sub-agents' logs.
    /// </summary>
    private void Keep(Report report)
    {
        var same = reports.FindIndex(kept => kept.Fields.SequenceEqual(report.Fields));
        if (same < 0)
        {
            reports.Add(report);
        }
        else if (reports[same].AgentId is null && report.AgentId is not null)
        {
            reports[same] = report;
        }
    }

    private void ApplyToSession(EventPayload payload)
    {
        if (payload is SessionStarted started)
        {
            Kind = started.Kind;
            LaunchDirectory ??= started.LaunchDirectory;
            MoveTo(started.WorkingDirectory, started.GitBranch, started.Repository);
            return;
        }

        ApplyCommon(payload);
    }

    /// <summary>
    /// The session as it is before its own log is read again from the start: its sub-agents, read from their own
    /// files, and their reports stay, because those files are not read again.
    /// </summary>
    public Session Restarted()
    {
        var restarted = new Session(Id);
        restarted.agents.AddRange(agents);
        restarted.reports.AddRange(reports.Where(r => r.AgentId is not null));
        return restarted;
    }

    /// <summary>
    /// Drops what a sub-agent's own file said, and its reports, because that file is read again from the start. Its
    /// end, which its parent's log may have said, stays (issue #30).
    /// </summary>
    public void ForgetAgent(string agentId)
    {
        var index = agents.FindIndex(a => a.Id == agentId);
        if (index < 0)
        {
            return;
        }

        if (agents[index].Finished)
        {
            agents[index] = agents[index].Forgotten();
        }
        else
        {
            agents.RemoveAt(index);
        }

        reports.RemoveAll(r => r.AgentId == agentId);
    }

    private static void ApplyToAgent(SubAgent agent, SessionEvent e)
    {
        agent.Touch(e.Timestamp);
        if (e.Payload is ToolCallStarted or SubAgentResumed)
        {
            agent.StartsTool(e.Timestamp);
        }

        switch (e.Payload)
        {
            case SubAgentStarted started:
                agent.Describe(started);
                break;
            case SubAgentFinished:
                agent.Finish(e.Timestamp);
                break;
            case SessionStarted started:
                agent.MoveTo(started.WorkingDirectory, started.GitBranch, started.Repository);
                break;
            default:
                agent.ApplyCommon(e.Payload);
                break;
        }

        agent.KeepFinished();
    }

    private SubAgent AgentFor(string id)
    {
        var agent = agents.Find(a => a.Id == id);
        if (agent is null)
        {
            agent = new SubAgent(id);
            agents.Add(agent);
        }

        return agent;
    }

    public SessionSnapshot ToSnapshot() => new(
        Id, Kind, SecretMask.Hide(Title), ProjectDirectory, WorktreePath, GitBranch, Model, StartedAt, LastActivityAt, Tokens,
        TotalTokens, Shown.Of(CurrentTool), Shown.Of(LastMessage), Shown.Of(Waiting), NeedsAttention,
        [.. agents.Select(a => a.ToSnapshot())], [.. reports.Select(Shown.Of)], [.. pullRequests],
        new DiagnosticsSnapshot(Diagnostics.Ignored, Diagnostics.Unrecognised, [.. Diagnostics.RecentUnrecognised.Select(Shown.Of)]),
        SecretMask.Hide(ScreenActivity), [.. backgroundShells.Values.Select(s => s with { Command = SecretMask.Hide(s.Command)! })]);
}
