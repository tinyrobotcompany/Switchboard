using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

public sealed class SessionTests
{
    private const string Id = "session-1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static SessionEvent Ev(EventPayload payload, int second = 0, string? agent = null) =>
        new(Id, agent, T0.AddSeconds(second), $"raw-{payload.GetType().Name}", payload);

    private static Session Started(string cwd = "/Users/example/demo", string? branch = "main")
    {
        var session = new Session(Id);
        session.Apply(Ev(new SessionStarted(AgentKind.ClaudeCode, cwd, branch)));
        return session;
    }

    [Fact]
    public void A_new_session_has_no_activity()
    {
        var session = new Session(Id);
        Assert.Equal(Id, session.Id);
        Assert.Null(session.Kind);
        Assert.Null(session.StartedAt);
        Assert.Equal(TokenUsage.Zero, session.Tokens);
        Assert.Empty(session.Agents);
        Assert.False(session.NeedsAttention);
    }

    [Fact]
    public void Session_started_sets_kind_location_and_start_time()
    {
        var session = Started();
        Assert.Equal(AgentKind.ClaudeCode, session.Kind);
        Assert.Equal("/Users/example/demo", session.ProjectDirectory);
        Assert.Null(session.WorktreePath);
        Assert.Equal("main", session.GitBranch);
        Assert.Equal(T0, session.StartedAt);
        Assert.Equal(T0, session.LastActivityAt);
    }

    [Theory]
    [InlineData("/Users/example/demo/.worktrees/feature-x", "/Users/example/demo")]
    [InlineData("/Users/example/demo/.claude/worktrees/agent-1", "/Users/example/demo")]
    public void A_worktree_directory_gives_the_project_and_the_worktree(string cwd, string project)
    {
        var session = Started(cwd);
        Assert.Equal(project, session.ProjectDirectory);
        Assert.Equal(cwd, session.WorktreePath);
    }

    [Fact]
    public void Location_changed_moves_the_session_to_another_directory_and_branch()
    {
        var session = Started();
        session.Apply(Ev(new LocationChanged("/Users/example/demo/.worktrees/fix", "fix/x"), 5));
        Assert.Equal("/Users/example/demo/.worktrees/fix", session.WorktreePath);
        Assert.Equal("fix/x", session.GitBranch);
    }

    [Fact]
    public void Model_changed_sets_the_model()
    {
        var session = Started();
        session.Apply(Ev(new ModelChanged("claude-opus-5-5")));
        Assert.Equal("claude-opus-5-5", session.Model);
    }

    [Fact]
    public void Times_track_the_earliest_and_latest_event_even_out_of_order()
    {
        var session = Started();
        session.Apply(Ev(new TitleChanged("t"), 30));
        session.Apply(Ev(new TitleChanged("t"), -10));
        session.Apply(new SessionEvent(Id, null, null, "{}", new TitleChanged("no time")));
        Assert.Equal(T0.AddSeconds(-10), session.StartedAt);
        Assert.Equal(T0.AddSeconds(30), session.LastActivityAt);
    }

    [Fact]
    public void Messages_keep_the_last_message()
    {
        var session = Started();
        session.Apply(Ev(new MessageAdded(MessageRole.User, "Build it")));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, "Done.")));
        Assert.Equal(new LastMessage(MessageRole.Assistant, "Done."), session.LastMessage);
    }

    [Fact]
    public void A_session_keeps_its_recent_conversation_in_order_with_times()
    {
        var session = Started();
        session.Apply(Ev(new MessageAdded(MessageRole.User, "Fix the race"), second: 1));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, "Reproduced it."), second: 2));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, "A sub-agent's report"), second: 3, agent: "a1"));

        Assert.Equal(
            [new RecentMessage(MessageRole.User, "Fix the race", T0.AddSeconds(1)), new RecentMessage(MessageRole.Assistant, "Reproduced it.", T0.AddSeconds(2))],
            session.RecentMessages); // The session's own conversation, not its sub-agents'.
    }

    [Fact]
    public void Only_the_last_thirty_messages_are_kept()
    {
        var session = Started();
        for (var i = 0; i < 35; i++)
        {
            session.Apply(Ev(new MessageAdded(MessageRole.Assistant, $"message {i}"), second: i));
        }

        Assert.Equal(30, session.RecentMessages.Count);
        Assert.Equal("message 5", session.RecentMessages[0].Text);
        Assert.Equal("message 34", session.RecentMessages[^1].Text);
    }

    [Fact]
    public void A_location_with_its_repository_puts_the_session_in_that_repository()
    {
        var session = Started("/Users/example/skills");

        session.Apply(Ev(new LocationChanged("/Users/example/codex-worktrees/voxa-fix", "fix/retry", "/Users/example/Voxa")));

        Assert.Equal("/Users/example/Voxa", session.ProjectDirectory);
        Assert.Equal("/Users/example/codex-worktrees/voxa-fix", session.WorktreePath);
        Assert.Equal("fix/retry", session.GitBranch);

        session.Apply(Ev(new LocationChanged("/Users/example/Weather_Station", "main", "/Users/example/Weather_Station")));

        Assert.Equal("/Users/example/Weather_Station", session.ProjectDirectory);
        Assert.Null(session.WorktreePath); // The repository's own working tree is no worktree.
    }

    [Fact]
    public void A_session_keeps_the_folder_it_was_launched_in_wherever_it_works()
    {
        var session = new Session(Id);

        session.Apply(Ev(new SessionStarted(AgentKind.ClaudeCode, "/Users/example/Voxa", "main", "/Users/example/Voxa", "/Users/example/Voxa/backend")));
        session.Apply(Ev(new LocationChanged("/Users/example/Weather_Station", "main", "/Users/example/Weather_Station")));

        Assert.Equal("/Users/example/Voxa/backend", session.LaunchDirectory); // Where a resume must run.
    }

    [Fact]
    public void Without_a_recorded_launch_folder_a_session_was_launched_where_it_started()
    {
        var session = new Session(Id);

        session.Apply(Ev(new SessionStarted(AgentKind.Codex, "/Users/example/Voxa", null)));

        Assert.Equal("/Users/example/Voxa", session.LaunchDirectory);
    }

    [Fact]
    public void A_session_started_in_a_repository_belongs_to_it()
    {
        var session = new Session(Id);

        session.Apply(Ev(new SessionStarted(AgentKind.Codex, "/Users/example/Voxa/.worktrees/fix", "fix/x", "/Users/example/Voxa")));

        Assert.Equal(("/Users/example/Voxa", "/Users/example/Voxa/.worktrees/fix"), (session.ProjectDirectory, session.WorktreePath));
    }

    [Fact]
    public void The_current_tool_is_the_latest_call_still_running()
    {
        var session = Started();
        session.Apply(Ev(new ToolCallStarted("c1", "Bash", "dotnet test")));
        session.Apply(Ev(new ToolCallStarted("c2", "Read", "README.md")));
        Assert.Equal(new CurrentTool("Read", "README.md"), session.CurrentTool);
        session.Apply(Ev(new ToolCallFinished("c2", Failed: false)));
        Assert.Equal(new CurrentTool("Bash", "dotnet test"), session.CurrentTool);
        session.Apply(Ev(new ToolCallFinished("c1", Failed: true)));
        Assert.Null(session.CurrentTool);
        session.Apply(Ev(new ToolCallFinished("unknown", Failed: false)));
        Assert.Null(session.CurrentTool);
    }

    [Theory]
    [InlineData(AttentionKind.Finished)]
    [InlineData(AttentionKind.Error)] // For example Codex's turn_aborted when Simon interrupts a running command.
    public void A_turn_that_ended_has_no_tool_still_running(AttentionKind ending)
    {
        // An interrupted command never logs its output, so the end of the turn is what ends it.
        var session = Started();
        session.Apply(Ev(new ToolCallStarted("c1", "exec", "sleep 60")));

        session.Apply(Ev(new AttentionRaised(ending, "interrupted")));

        Assert.Null(session.CurrentTool);
        session.Apply(Ev(new ToolCallFinished("c1", Failed: false))); // A late output changes nothing.
        Assert.Null(session.CurrentTool);
    }

    [Theory]
    [InlineData(AttentionKind.PermissionPrompt)]
    [InlineData(AttentionKind.QuestionToSimon)]
    public void Waiting_for_Simon_mid_turn_keeps_the_running_tool(AttentionKind waiting)
    {
        var session = Started();
        session.Apply(Ev(new ToolCallStarted("c1", "Bash", "rm -rf build")));

        session.Apply(Ev(new AttentionRaised(waiting, "Allow?")));

        Assert.Equal(new CurrentTool("Bash", "rm -rf build"), session.CurrentTool);
    }

    [Fact]
    public void Tokens_add_up()
    {
        var session = Started();
        session.Apply(Ev(new TokensUsed(new TokenUsage(10, 5, 100, 20, 0))));
        session.Apply(Ev(new TokensUsed(new TokenUsage(1, 2, 3, 4, 1))));
        Assert.Equal(new TokenUsage(11, 7, 103, 24, 1), session.Tokens);
        Assert.Equal(11 + 7 + 103 + 24, session.Tokens.Total);
    }

    [Fact]
    public void Attention_is_raised_and_cleared_by_the_next_activity()
    {
        var session = Started();
        session.Apply(Ev(new AttentionRaised(AttentionKind.PermissionPrompt, "Bash: rm -rf build")));
        Assert.Equal(new Attention(AttentionKind.PermissionPrompt, "Bash: rm -rf build"), session.Attention);
        Assert.True(session.NeedsAttention);
        session.Apply(Ev(new TokensUsed(TokenUsage.Zero)));
        Assert.NotNull(session.Attention);
        session.Apply(Ev(new ToolCallFinished("c1", Failed: false)));
        Assert.Null(session.Attention);
        Assert.False(session.NeedsAttention);
    }

    [Theory]
    [InlineData(AttentionKind.PermissionPrompt)]
    [InlineData(AttentionKind.WorkflowLaunchPrompt)]
    [InlineData(AttentionKind.QuestionToSimon)]
    [InlineData(AttentionKind.LargeWorkflowWarning)]
    [InlineData(AttentionKind.Error)]
    public void Every_attention_kind_on_the_session_but_a_finished_turn_needs_Simon(AttentionKind kind)
    {
        var session = Started();
        session.Apply(Ev(new AttentionRaised(kind, null)));
        Assert.True(session.NeedsAttention);
    }

    [Fact]
    public void A_finished_turn_of_the_session_is_shown_but_does_not_need_Simon()
    {
        // Simon, 2026-12-04: finished sessions stay in their project, out of "Needs you".
        var session = Started();
        session.Apply(Ev(new AttentionRaised(AttentionKind.Finished, null)));
        Assert.Equal(new Attention(AttentionKind.Finished, null), session.Attention);
        Assert.False(session.NeedsAttention);
    }

    [Fact]
    public void Sub_agents_are_attached_with_their_details_and_their_own_activity()
    {
        var session = Started();
        session.Apply(Ev(new SubAgentStarted("Scaffold backend", "workflow-subagent", "claude-opus-5-5",
            ParentAgentId: null, WorkflowRunId: "wf_1", WorkflowPhase: "Build"), 1, "a1"));
        session.Apply(Ev(new LocationChanged("/Users/example/demo/.worktrees/backend", "feat/backend"), 2, "a1"));
        session.Apply(Ev(new ToolCallStarted("c1", "Bash", "dotnet build"), 3, "a1"));
        session.Apply(Ev(new TokensUsed(new TokenUsage(1, 1, 0, 0, 0)), 3, "a1"));
        session.Apply(Ev(new TokensUsed(new TokenUsage(2, 2, 0, 0, 0)), 4));

        var agent = Assert.Single(session.Agents);
        Assert.Equal("a1", agent.Id);
        Assert.Equal("Scaffold backend", agent.Description);
        Assert.Equal("workflow-subagent", agent.AgentType);
        Assert.Equal("claude-opus-5-5", agent.Model);
        Assert.Equal("wf_1", agent.WorkflowRunId);
        Assert.Equal("Build", agent.WorkflowPhase);
        Assert.Equal("/Users/example/demo/.worktrees/backend", agent.WorktreePath);
        Assert.Equal("feat/backend", agent.GitBranch);
        Assert.Equal(new CurrentTool("Bash", "dotnet build"), agent.CurrentTool);
        Assert.False(agent.Finished);
        Assert.Equal(T0.AddSeconds(1), agent.StartedAt);
        Assert.Equal(new TokenUsage(1, 1, 0, 0, 0), agent.Tokens);
        Assert.Equal(new TokenUsage(2, 2, 0, 0, 0), session.Tokens);
        Assert.Equal(new TokenUsage(3, 3, 0, 0, 0), session.TotalTokens);
        Assert.Null(session.CurrentTool);
        Assert.Equal("main", session.GitBranch);
    }

    [Fact]
    public void A_sub_agent_seen_before_its_start_event_is_created_then_completed()
    {
        var session = Started();
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, "working"), 1, "a2"));
        Assert.Equal("", Assert.Single(session.Agents).Description);
        session.Apply(Ev(new SubAgentStarted("Review", "general-purpose", "m", "a1", null, null), 2, "a2"));
        var agent = Assert.Single(session.Agents);
        Assert.Equal("Review", agent.Description);
        Assert.Equal("a1", agent.ParentAgentId);
        Assert.Equal(new LastMessage(MessageRole.Assistant, "working"), agent.LastMessage);
        session.Apply(Ev(new ModelChanged("m2"), 3, "a2"));
        Assert.Equal("m2", agent.Model);
    }

    [Fact]
    public void A_finished_sub_agent_has_no_running_tool_or_attention()
    {
        var session = Started();
        session.Apply(Ev(new ToolCallStarted("c1", "Bash", "x"), 1, "a1"));
        session.Apply(Ev(new AttentionRaised(AttentionKind.PermissionPrompt, null), 2, "a1"));
        Assert.True(session.NeedsAttention);
        session.Apply(Ev(new SubAgentFinished(), 3, "a1"));
        var agent = Assert.Single(session.Agents);
        Assert.True(agent.Finished);
        Assert.Null(agent.CurrentTool);
        Assert.Null(agent.Attention);
        Assert.False(session.NeedsAttention);
    }

    [Fact]
    public void A_sub_agent_can_belong_to_a_named_workflow()
    {
        var session = Started();
        session.Apply(Ev(new SubAgentStarted("review:0", "workflow-subagent", "m", null, "wf_1", "Review", "skill-audit"), 1, "a1"));

        Assert.Equal("skill-audit", Assert.Single(session.Agents).WorkflowName);
        Assert.Equal("skill-audit", Assert.Single(session.ToSnapshot().Agents).WorkflowName);
    }

    [Fact]
    public void A_finished_sub_agent_that_starts_a_tool_again_was_continued_and_works_again()
    {
        var session = Started();
        session.Apply(Ev(new SubAgentFinished(), 1, "a1"));
        session.Apply(Ev(new ToolCallStarted("c2", "Read", "notes.md"), 2, "a1"));

        var agent = Assert.Single(session.Agents);
        Assert.False(agent.Finished);
        Assert.Equal(new CurrentTool("Read", "notes.md"), agent.CurrentTool);
    }

    [Fact]
    public void Work_of_a_finished_sub_agent_read_after_its_end_does_not_make_it_work_again()
    {
        // The parent's log, read first, says it finished at 10 s; its own file, read next, still shows its last tool.
        var session = Started();
        session.Apply(Ev(new SubAgentFinished(), 10, "a1"));
        session.Apply(Ev(new ToolCallStarted("c1", "WebFetch", "react.dev"), 5, "a1"));
        session.Apply(Ev(new AttentionRaised(AttentionKind.PermissionPrompt, "WebFetch"), 6, "a1"));
        session.Apply(Ev(new TokensUsed(new TokenUsage(1, 1, 0, 0, 0)), 6, "a1"));

        var agent = Assert.Single(session.Agents);
        Assert.True(agent.Finished);
        Assert.Null(agent.CurrentTool);
        Assert.Null(agent.Attention);
        Assert.Equal(new TokenUsage(1, 1, 0, 0, 0), agent.Tokens);
        Assert.False(session.NeedsAttention);
    }

    [Fact]
    public void A_sub_agent_forgotten_before_its_own_file_is_read_again_stays_finished_as_its_parent_said()
    {
        var session = Started();
        session.Apply(Ev(new ToolCallStarted("c1", "WebFetch", "x"), 1, "a1"));
        session.Apply(Ev(new SubAgentFinished(), 10, "a1"));

        session.ForgetAgent("a1");
        session.Apply(Ev(new SubAgentStarted("Read docs", "web-fetch", null, null, null, null), 1, "a1"));
        session.Apply(Ev(new ToolCallStarted("c1", "WebFetch", "x"), 2, "a1"));

        var agent = Assert.Single(session.Agents);
        Assert.Equal("Read docs", agent.Description);
        Assert.True(agent.Finished);
        Assert.Null(agent.CurrentTool);
    }

    [Fact]
    public void A_session_restarted_from_its_log_keeps_its_sub_agents_and_their_reports()
    {
        var session = Started();
        session.Apply(Ev(new TitleChanged("Before"), 1));
        session.Apply(Ev(new SubAgentStarted("Review", null, null, null, null, null), 2, "a1"));
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "review")]), 3, "a1"));
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "main")]), 4));

        var restarted = session.Restarted();

        Assert.Equal(Id, restarted.Id);
        Assert.Null(restarted.Title);
        Assert.Equal("Review", Assert.Single(restarted.Agents).Description);
        Assert.Equal("a1", Assert.Single(restarted.ToSnapshot().Reports).AgentId);
    }

    [Fact]
    public void A_forgotten_sub_agent_goes_with_its_reports_and_the_rest_stays()
    {
        var session = Started();
        session.Apply(Ev(new SubAgentStarted("Review", null, null, null, null, null), 1, "a1"));
        session.Apply(Ev(new SubAgentStarted("Build", null, null, null, null, null), 1, "a2"));
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "review")]), 2, "a1"));
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "main")]), 3));

        session.ForgetAgent("a1");
        session.ForgetAgent("unknown");

        Assert.Equal("Build", Assert.Single(session.Agents).Description);
        Assert.Null(Assert.Single(session.ToSnapshot().Reports).AgentId);
        Assert.Equal(AgentKind.ClaudeCode, session.Kind);
    }

    [Fact]
    public void A_finished_turn_of_a_sub_agent_does_not_need_Simon()
    {
        var session = Started();
        session.Apply(Ev(new AttentionRaised(AttentionKind.Finished, null), 1, "a1"));
        Assert.False(session.NeedsAttention);
        session.Apply(Ev(new AttentionRaised(AttentionKind.Error, "API error"), 2, "a1"));
        Assert.True(session.NeedsAttention);
    }

    [Fact]
    public void Reports_are_kept_word_for_word_with_their_agent()
    {
        var session = Started();
        var fields = new[] { new ReportField("AGENT", "backend"), new ReportField("Changes", "- added x\n- added y") };
        session.Apply(Ev(new ReportReceived(fields), 7, "a1"));
        var report = Assert.Single(session.Reports);
        Assert.Equal("a1", report.AgentId);
        Assert.Equal(T0.AddSeconds(7), report.Timestamp);
        Assert.Equal(fields, report.Fields);
    }

    [Fact]
    public void A_sub_agent_report_counts_as_its_activity()
    {
        var session = Started();
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "x")]), 9, "a1"));
        var agent = Assert.Single(session.Agents);
        Assert.Equal("a1", agent.Id);
        Assert.Equal(T0.AddSeconds(9), agent.LastActivityAt);
    }

    [Fact]
    public void A_pull_request_written_another_way_is_still_listed_once()
    {
        var session = Started();
        session.Apply(Ev(new PullRequestOpened(64, "https://github.com/o/r/pull/64")));
        session.Apply(Ev(new PullRequestOpened(64, "https://GitHub.com/o/r/pull/64/")));
        session.Apply(Ev(new PullRequestOpened(64, "https://github.com/o/other/pull/64")));
        Assert.Equal(2, session.PullRequests.Count);
    }

    [Fact]
    public void Pull_requests_are_listed_once_each()
    {
        var session = Started();
        session.Apply(Ev(new PullRequestOpened(64, "https://github.com/o/r/pull/64")));
        session.Apply(Ev(new PullRequestOpened(64, "https://github.com/o/r/pull/64")));
        session.Apply(Ev(new PullRequestOpened(65, "https://github.com/o/r/pull/65")));
        Assert.Equal(new[] { 64, 65 }, session.PullRequests.Select(pr => pr.Number));
    }

    [Fact]
    public void Title_changed_sets_the_title()
    {
        var session = Started();
        session.Apply(Ev(new TitleChanged("Scaffold the backend")));
        Assert.Equal("Scaffold the backend", session.Title);
    }

    [Fact]
    public void Ignored_and_unrecognised_lines_are_counted_and_unrecognised_raw_lines_kept()
    {
        var session = Started();
        session.Apply(Ev(new IgnoredLine("file-history-snapshot")));
        session.Apply(new SessionEvent(Id, "a1", null, "{\"type\":\"new-thing\"}", new UnrecognisedLine("unknown type new-thing")));
        Assert.Equal(1, session.Diagnostics.Ignored);
        Assert.Equal(1, session.Diagnostics.Unrecognised);
        var kept = Assert.Single(session.Diagnostics.RecentUnrecognised);
        Assert.Equal("{\"type\":\"new-thing\"}", kept.Raw);
        Assert.Equal("unknown type new-thing", kept.Reason);
        Assert.Equal("a1", kept.AgentId);
        Assert.Empty(session.Agents);
    }

    [Fact]
    public void Only_the_latest_unrecognised_lines_are_kept_but_all_are_counted()
    {
        var session = Started();
        for (var i = 0; i < Diagnostics.KeptUnrecognisedLines + 5; i++)
        {
            session.Apply(new SessionEvent(Id, null, null, $"line {i}", new UnrecognisedLine("x")));
        }
        Assert.Equal(Diagnostics.KeptUnrecognisedLines + 5, session.Diagnostics.Unrecognised);
        Assert.Equal(Diagnostics.KeptUnrecognisedLines, session.Diagnostics.RecentUnrecognised.Count);
        Assert.Equal("line 5", session.Diagnostics.RecentUnrecognised[0].Raw);
    }

    [Fact]
    public void An_event_for_another_session_is_refused()
    {
        var session = Started();
        var other = new SessionEvent("other", null, null, "{}", new TitleChanged("x"));
        Assert.Throws<ArgumentException>(() => session.Apply(other));
    }

    [Fact]
    public void The_snapshot_copies_the_session_and_its_sub_agents()
    {
        var session = Started();
        session.Apply(Ev(new TitleChanged("t"), 1));
        session.Apply(Ev(new SubAgentStarted("Review", "general-purpose", "m", null, null, null), 2, "a1"));
        session.Apply(Ev(new IgnoredLine("x"), 3));

        var snapshot = session.ToSnapshot();
        Assert.Equal(Id, snapshot.Id);
        Assert.Equal("t", snapshot.Title);
        Assert.Equal(AgentKind.ClaudeCode, snapshot.Kind);
        Assert.Equal(T0.AddSeconds(3), snapshot.LastActivityAt);
        Assert.Equal(1, snapshot.Diagnostics.Ignored);
        var agent = Assert.Single(snapshot.Agents);
        Assert.Equal(("a1", "Review", "m", false), (agent.Id, agent.Description, agent.Model, agent.Finished));
    }

    [Fact]
    public void Session_lists_cannot_be_changed_from_outside()
    {
        var session = Started();
        session.Apply(Ev(new SubAgentStarted("d", null, null, null, null, null), 1, "a1"));
        session.Apply(Ev(new ReportReceived([new ReportField("AGENT", "x")])));
        session.Apply(Ev(new PullRequestOpened(1, "https://github.com/o/r/pull/1")));

        Assert.Throws<NotSupportedException>(() => ((IList<SubAgent>)session.Agents).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<Report>)session.Reports).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<PullRequest>)session.PullRequests).Clear());
        Assert.Single(session.Agents);
        Assert.Single(session.Reports);
        Assert.Single(session.PullRequests);
    }

    [Fact]
    public void A_sub_agent_snapshot_shows_its_project_outside_a_worktree()
    {
        var session = Started();
        session.Apply(Ev(new LocationChanged("/Users/example/other", "main"), 1, "a1"));
        var agent = Assert.Single(session.ToSnapshot().Agents);
        Assert.Equal("/Users/example/other", agent.ProjectDirectory);
        Assert.Null(agent.WorktreePath);
    }
}
