using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Tests.Claude;

public sealed class ClaudeTranscriptReaderTests
{
    private const string Id = "s-1";
    private const string Time = "2026-12-01T18:47:30.096Z";
    private const string Where = "\"cwd\":\"/repo\",\"gitBranch\":\"main\"";

    private readonly ClaudeTranscriptReader reader = new(Id);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_reader_needs_a_session_id(string sessionId) =>
        Assert.Throws<ArgumentException>(() => new ClaudeTranscriptReader(sessionId));

    // Session start and location

    [Fact]
    public void The_first_line_with_a_working_directory_starts_the_session()
    {
        var events = reader.Read(User("\"hello\"", Where));

        var started = Assert.IsType<SessionStarted>(events[0].Payload);
        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, "/repo", "main"), started);
        Assert.Equal(Id, events[0].SessionId);
        Assert.Null(events[0].AgentId);
        Assert.Equal(DateTimeOffset.Parse(Time), events[0].Timestamp);
    }

    [Fact]
    public void A_line_without_a_branch_starts_the_session_without_one()
    {
        var events = reader.Read("{\"type\":\"attachment\",\"cwd\":\"/repo\",\"gitBranch\":\"\"}");

        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, "/repo", null), events[0].Payload);
    }

    [Fact]
    public void An_unchanged_location_is_not_repeated_and_a_change_is_reported()
    {
        reader.Read(User("\"a\"", Where));

        Assert.DoesNotContain(reader.Read(User("\"b\"", Where)), e => e.Payload is SessionStarted or LocationChanged);
        Assert.Equal(
            new LocationChanged("/repo/.worktrees/x", "feat/x"),
            reader.Read(User("\"c\"", "\"cwd\":\"/repo/.worktrees/x\",\"gitBranch\":\"feat/x\""))[0].Payload);
        Assert.Equal(
            new LocationChanged("/repo/.worktrees/x", "main"),
            reader.Read(User("\"d\"", "\"cwd\":\"/repo/.worktrees/x\",\"gitBranch\":\"main\""))[0].Payload);
    }

    // User lines

    [Fact]
    public void Plain_user_text_is_a_user_message()
    {
        Assert.Equal(new MessageAdded(MessageRole.User, "hello"), Payloads(User("\"hello\""))[0]);
        Assert.Equal(
            new MessageAdded(MessageRole.User, "one\ntwo"),
            Payloads(User("[{\"type\":\"text\",\"text\":\"one\"},{\"type\":\"text\",\"text\":\"two\"}]"))[0]);
    }

    [Theory]
    [InlineData("\"<command-name>/clear</command-name>\"", "")]
    [InlineData("\"<local-command-stdout>ok</local-command-stdout>\"", "")]
    [InlineData("\"<system-reminder>x</system-reminder>\"", "")]
    [InlineData("\"<task-notification>done</task-notification>\"", "")]
    [InlineData("\"note\"", ",\"isMeta\":true")]
    [InlineData("\"[elided 731 characters]\"", ",\"origin\":{\"kind\":\"task-notification\"}")]
    public void Meta_and_system_injected_user_text_is_ignored(string content, string extra)
    {
        var payloads = Payloads(User(content, extra.TrimStart(',')));

        Assert.Equal([new IgnoredLine("user/meta")], payloads);
    }

    [Fact]
    public void Tool_results_finish_their_tool_calls()
    {
        var payloads = Payloads(User(
            "[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"content\":\"ok\"}," +
            "{\"type\":\"tool_result\",\"tool_use_id\":\"t2\",\"is_error\":true,\"content\":\"denied\"}]"));

        Assert.Equal([new ToolCallFinished("t1", false), new ToolCallFinished("t2", true)], payloads);
    }

    [Theory]
    [InlineData("\"[Request interrupted by user]\"")]
    [InlineData("[{\"type\":\"text\",\"text\":\"[Request interrupted by user for tool use]\"}]")]
    public void An_interrupted_turn_is_finished_not_an_error(string content)
    {
        var payload = Assert.IsType<AttentionRaised>(Payloads(User(content)).Single());

        // Simon stopped it himself: it waits for his next message, nothing went wrong (Simon, 2026-12-10).
        Assert.Equal(AttentionKind.Finished, payload.Kind);
        Assert.StartsWith("Request interrupted by user", payload.Detail);
    }

    [Fact]
    public void A_user_line_with_nothing_to_report_is_ignored() =>
        Assert.Equal([new IgnoredLine("user")], Payloads(User("[{\"type\":\"image\"}]")));

    // Assistant lines

    [Fact]
    public void Assistant_text_is_an_assistant_message_and_the_first_model_is_reported()
    {
        var payloads = Payloads(Assistant("m1", "[{\"type\":\"text\",\"text\":\"Done.\"}]"));

        Assert.Equal([new ModelChanged("claude-x"), new MessageAdded(MessageRole.Assistant, "Done.")], payloads);
    }

    [Fact]
    public void The_model_is_reported_again_only_when_it_changes()
    {
        reader.Read(Assistant("m1", Text("a")));

        Assert.DoesNotContain(Payloads(Assistant("m2", Text("b"))), p => p is ModelChanged);
        Assert.Contains(new ModelChanged("claude-y"), Payloads(Assistant("m3", Text("c"), model: "claude-y")));
    }

    [Fact]
    public void A_synthetic_model_is_not_a_model_change() =>
        Assert.DoesNotContain(Payloads(Assistant("m1", Text("a"), model: "<synthetic>")), p => p is ModelChanged);

    [Theory]
    [InlineData("Bash", "{\"command\":\"ls -la\\nrm x\",\"description\":\"List\"}", "ls -la")]
    [InlineData("Read", "{\"file_path\":\"/repo/a.txt\"}", "/repo/a.txt")]
    [InlineData("Write", "{\"file_path\":\"/repo/b.txt\",\"content\":\"x\"}", "/repo/b.txt")]
    [InlineData("Edit", "{\"file_path\":\"/repo/c.txt\"}", "/repo/c.txt")]
    [InlineData("NotebookEdit", "{\"notebook_path\":\"/repo/n.ipynb\"}", "/repo/n.ipynb")]
    [InlineData("Grep", "{\"pattern\":\"TODO\",\"path\":\"/repo\"}", "TODO")]
    [InlineData("Glob", "{\"pattern\":\"**/*.cs\"}", "**/*.cs")]
    [InlineData("Agent", "{\"description\":\"List files\",\"prompt\":\"ls\"}", "")]
    [InlineData("Bash", "{}", "")]
    [InlineData("Bash", "{\"command\":42}", "")]
    public void Tool_use_starts_a_tool_call_with_a_short_summary(string name, string input, string summary)
    {
        var payloads = Payloads(Assistant("m1", $"[{{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"{name}\",\"input\":{input}}}]"));

        Assert.Contains(new ToolCallStarted("t1", name, summary), payloads);
    }

    // Simon's screenshot of 2026-12-11 10:57: Claude Code waited for his answer to its question, but the session was listed
    // as Working ("AskUserQuestion:"), because the question was read as a tool still running.
    [Fact]
    public void A_question_to_Simon_waits_for_him_with_its_first_question()
    {
        const string input = "{\"questions\":[" +
            "{\"question\":\"How should it be published?\",\"header\":\"apt hosting\",\"options\":[]}," +
            "{\"question\":\"How many versions should it keep?\",\"header\":\"Versions\",\"options\":[]}]}";

        var payloads = Payloads(Assistant("m1", $"[{{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"AskUserQuestion\",\"input\":{input}}}]"));

        Assert.Contains(new ToolCallStarted("t1", "AskUserQuestion", ""), payloads);
        Assert.Equal(new AttentionRaised(AttentionKind.QuestionToSimon, "How should it be published? (and 1 more question)"), payloads[^1]);
    }

    [Theory]
    [InlineData("{\"questions\":[{\"question\":\"Merge now?\"}]}", "Merge now?")]
    [InlineData("{\"questions\":[]}", null)]
    [InlineData("{}", null)]
    [InlineData("{\"questions\":[{\"question\":42}]}", null)]
    public void A_question_without_readable_text_still_waits_for_Simon(string input, string? detail)
    {
        var payloads = Payloads(Assistant("m1", $"[{{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"AskUserQuestion\",\"input\":{input}}}]"));

        Assert.Equal(new AttentionRaised(AttentionKind.QuestionToSimon, detail), payloads[^1]);
    }

    [Fact]
    public void A_tool_summary_is_at_most_200_characters()
    {
        var command = new string('x', 300);
        var payloads = Payloads(Assistant("m1", $"[{{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"Bash\",\"input\":{{\"command\":\"{command}\"}}}}]"));

        Assert.Equal(200, payloads.OfType<ToolCallStarted>().Single().Summary.Length);
    }

    [Fact]
    public void Usage_is_counted_once_per_message_id()
    {
        const string usage = "{\"input_tokens\":2,\"output_tokens\":190,\"cache_read_input_tokens\":23741," +
            "\"cache_creation_input_tokens\":4469,\"output_tokens_details\":{\"thinking_tokens\":149}}";

        var first = Payloads(Assistant("m1", "[{\"type\":\"thinking\",\"thinking\":\"\"}]", usage: usage));
        var second = Payloads(Assistant("m1", Text("a"), usage: usage));
        var next = Payloads(Assistant("m2", Text("b"), usage: "{\"input_tokens\":1,\"output_tokens\":1}"));

        Assert.Contains(new TokensUsed(new TokenUsage(2, 190, 23741, 4469, 149)), first);
        Assert.DoesNotContain(second, p => p is TokensUsed);
        Assert.Contains(new TokensUsed(new TokenUsage(1, 1, 0, 0, 0)), next);
    }

    [Fact]
    public void A_thinking_line_whose_usage_was_already_counted_is_ignored()
    {
        reader.Read(Assistant("m1", Text("a")));

        Assert.Equal([new IgnoredLine("assistant")], Payloads(Assistant("m1", "[{\"type\":\"thinking\",\"thinking\":\"\"}]")));
    }

    [Theory]
    [InlineData(",\"isApiErrorMessage\":true", "API Error: overloaded")]
    [InlineData(",\"error\":\"rate_limit\"", "API Error: overloaded")]
    public void An_api_error_raises_error_attention_with_its_text(string flag, string detail)
    {
        var payloads = Payloads(Assistant("m1", Text("API Error: overloaded"), model: "<synthetic>", extra: flag));

        Assert.Equal([new AttentionRaised(AttentionKind.Error, detail)], payloads);
    }

    [Fact]
    public void An_api_error_without_text_uses_the_error_code() =>
        Assert.Equal(
            [new AttentionRaised(AttentionKind.Error, "rate_limit")],
            Payloads(Assistant("m1", "[]", model: "<synthetic>", extra: ",\"error\":\"rate_limit\"")));

    // Other line types

    [Fact]
    public void An_ai_title_changes_the_title() =>
        Assert.Equal(
            [new TitleChanged("Fix the login bug")],
            Payloads("{\"type\":\"ai-title\",\"aiTitle\":\"Fix the login bug\",\"sessionId\":\"s-1\"}"));

    [Fact]
    public void A_pr_link_opens_a_pull_request() =>
        Assert.Equal(
            [new PullRequestOpened(42, "https://github.com/o/r/pull/42")],
            Payloads("{\"type\":\"pr-link\",\"prNumber\":42,\"prRepository\":\"o/r\",\"prUrl\":\"https://github.com/o/r/pull/42\"}"));

    [Fact]
    public void A_turn_duration_means_the_turn_finished() =>
        Assert.Equal(
            [new AttentionRaised(AttentionKind.Finished, null)],
            Payloads("{\"type\":\"system\",\"subtype\":\"turn_duration\",\"durationMs\":1200}"));

    [Theory]
    [InlineData("session-owner")]
    [InlineData("queue-operation")]
    [InlineData("attachment")]
    [InlineData("api-request")]
    [InlineData("cost-state")]
    [InlineData("last-prompt")]
    [InlineData("file-history-snapshot")]
    public void Known_internal_types_are_ignored(string type) =>
        Assert.Equal([new IgnoredLine(type)], Payloads($"{{\"type\":\"{type}\"}}"));

    [Theory]
    [InlineData("stop_hook_summary")]
    [InlineData("informational")]
    [InlineData("compact_boundary")]
    [InlineData("away_summary")]
    public void Known_system_subtypes_are_ignored(string subtype) =>
        Assert.Equal([new IgnoredLine($"system/{subtype}")], Payloads($"{{\"type\":\"system\",\"subtype\":\"{subtype}\"}}"));

    [Fact]
    public void Sidechain_lines_are_ignored_until_sub_agents_are_read()
    {
        var payloads = Payloads(Assistant("m1", Text("a"), extra: ",\"isSidechain\":true," + Where));

        Assert.Equal([new IgnoredLine("sidechain")], payloads);
        Assert.IsType<SessionStarted>(reader.Read(User("\"x\"", Where))[0].Payload);
    }

    // Bad input never throws

    [Theory]
    [InlineData("not json", "invalid JSON")]
    [InlineData("{\"type\":\"user\",\"message\":{\"role\"", "invalid JSON")]
    [InlineData("", "empty line")]
    [InlineData("[1,2]", "not a JSON object")]
    [InlineData("{\"message\":{}}", "no line type")]
    [InlineData("{\"type\":\"brand-new\"}", "unknown line type 'brand-new'")]
    [InlineData("{\"type\":\"system\",\"subtype\":\"brand-new\"}", "unknown line type 'system/brand-new'")]
    public void A_line_that_cannot_be_read_is_unrecognised(string line, string reason)
    {
        var e = Assert.Single(reader.Read(line));

        Assert.StartsWith(reason, Assert.IsType<UnrecognisedLine>(e.Payload).Reason);
        Assert.Same(line, e.Raw);
    }

    [Theory]
    [InlineData("{\"type\":\"pr-link\",\"prNumber\":0,\"prUrl\":\"u\"}")]
    [InlineData("{\"type\":\"pr-link\",\"prNumber\":\"x\",\"prUrl\":\"u\"}")]
    [InlineData("{\"type\":\"ai-title\",\"aiTitle\":\" \"}")]
    [InlineData("{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\"}]}}")]
    [InlineData("{\"type\":\"user\",\"message\":{\"content\":7}}")]
    [InlineData("{\"type\":\"user\"}")]
    [InlineData("{\"type\":\"assistant\",\"message\":{\"id\":\"m\",\"content\":[{\"type\":\"tool_use\",\"name\":\"Bash\"}]}}")]
    [InlineData("{\"type\":\"assistant\",\"message\":{\"id\":\"m\",\"content\":[],\"usage\":{\"input_tokens\":-1}}}")]
    [InlineData("{\"type\":\"assistant\",\"message\":{\"id\":\"m\",\"content\":[],\"usage\":{\"input_tokens\":\"x\"}}}")]
    [InlineData("{\"type\":\"user\",\"cwd\":7,\"message\":{\"content\":\"x\"}}")]
    public void A_line_whose_payload_cannot_be_built_is_unrecognised(string line)
    {
        var e = Assert.Single(reader.Read(line));

        Assert.IsType<UnrecognisedLine>(e.Payload);
    }

    [Fact]
    public void A_bad_line_changes_no_state_and_the_next_line_is_read_normally()
    {
        reader.Read("{\"type\":\"assistant\",\"cwd\":\"/repo\",\"message\":{\"id\":\"m1\",\"model\":\"claude-x\",\"content\":[{\"type\":\"tool_use\"}],\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}}");

        var payloads = Payloads(Assistant("m1", Text("a"), usage: "{\"input_tokens\":1,\"output_tokens\":1}", extra: "," + Where));

        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, "/repo", "main"), payloads[0]);
        Assert.Contains(new ModelChanged("claude-x"), payloads);
        Assert.Contains(new TokensUsed(new TokenUsage(1, 1, 0, 0, 0)), payloads);
    }

    [Fact]
    public void An_unparseable_timestamp_is_left_out() =>
        Assert.Null(reader.Read("{\"type\":\"cost-state\",\"timestamp\":\"yesterday\"}")[0].Timestamp);

    private IReadOnlyList<EventPayload> Payloads(string line) => [.. reader.Read(line).Select(e => e.Payload)];

    // Review findings (workflow verifier, PR #70)

    [Fact]
    public void Tool_results_on_a_meta_or_origin_line_still_finish_their_calls()
    {
        var payloads = Payloads(User("[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\"}]", "\"origin\":{\"kind\":\"x\"}"));
        Assert.Contains(new ToolCallFinished("t1", false), payloads);
    }

    [Fact]
    public void A_meta_line_without_content_is_ignored_not_unrecognised() =>
        Assert.Equal([new IgnoredLine("user/meta")], Payloads("{\"type\":\"user\",\"isMeta\":true}"));

    [Fact]
    public void A_line_without_a_branch_key_keeps_the_branch()
    {
        reader.Read("{\"type\":\"attachment\",\"cwd\":\"/r\",\"gitBranch\":\"main\"}");
        Assert.Equal([new IgnoredLine("attachment")], Payloads("{\"type\":\"attachment\",\"cwd\":\"/r\"}"));
        Assert.Equal([new IgnoredLine("attachment")], Payloads("{\"type\":\"attachment\",\"cwd\":\"/r\",\"gitBranch\":\"main\"}"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData(null)]
    public void Usage_without_a_message_id_is_skipped_and_the_rest_of_the_line_kept(string? id)
    {
        var idField = id is null ? "" : $"\"id\":{id},";
        var line = $"{{\"type\":\"assistant\",\"timestamp\":\"{Time}\",\"message\":{{{idField}\"model\":\"claude-x\"," +
            "\"content\":[{\"type\":\"text\",\"text\":\"hello\"}],\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}";
        var first = Payloads(line);
        Assert.Contains(new MessageAdded(MessageRole.Assistant, "hello"), first);
        Assert.DoesNotContain(first, p => p is TokensUsed);
        Assert.DoesNotContain(Payloads(line), p => p is TokensUsed);
    }

    [Fact]
    public void A_summary_never_ends_in_half_a_character()
    {
        var command = new string('a', 199) + "😀";
        var payloads = Payloads(Assistant("m1", $"[{{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"Bash\",\"input\":{{\"command\":\"{command}\"}}}}]"));
        var summary = payloads.OfType<ToolCallStarted>().Single().Summary;
        Assert.Equal(new string('a', 199), summary);
    }

    [Fact]
    public void A_summary_uses_the_first_line_that_is_not_blank()
    {
        var payloads = Payloads(Assistant("m1", "[{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"Bash\",\"input\":{\"command\":\"\\n  \\ngit status\\nmore\"}}]"));
        Assert.Equal("git status", payloads.OfType<ToolCallStarted>().Single().Summary);
    }

    [Fact]
    public void Thinking_blocks_are_known_and_add_nothing()
    {
        var payloads = Payloads(Assistant("m1", """[{"type":"thinking","thinking":""},{"type":"redacted_thinking","data":"x"}]"""));
        Assert.DoesNotContain(payloads, p => p is UnrecognisedLine);
    }

    [Fact]
    public void An_unknown_assistant_block_is_counted_as_unrecognised_and_the_rest_is_kept()
    {
        var payloads = Payloads(Assistant("m1", """[{"type":"new_block"},{"type":"text","text":"hi"}]"""));
        Assert.Contains(new MessageAdded(MessageRole.Assistant, "hi"), payloads);
        Assert.Contains(payloads, p => p is UnrecognisedLine { Reason: "unknown assistant content block 'new_block'" });
    }

    // Shells survive independently of turns (Simon, 2026-12-14); sub-agent waits still describe agent work.

    private const string Background = "Background";

    private static string BackgroundShell(string toolUseId, string taskId) =>
        User($"[{{\"type\":\"tool_result\",\"tool_use_id\":\"{toolUseId}\",\"content\":\"Command running in background with ID: {taskId}.\"}}]",
            $"\"toolUseResult\":{{\"stdout\":\"\",\"backgroundTaskId\":\"{taskId}\"}}");

    private static string BackgroundAgent(string toolUseId, string agentId) =>
        User($"[{{\"type\":\"tool_result\",\"tool_use_id\":\"{toolUseId}\",\"content\":[{{\"type\":\"text\",\"text\":\"Async agent launched successfully.\"}}]}}]",
            $"\"toolUseResult\":{{\"isAsync\":true,\"status\":\"async_launched\",\"agentId\":\"{agentId}\"}}");

    private static string Notification(string taskId) =>
        User($"\"<task-notification>\\n<task-id>{taskId}</task-id>\\n<status>completed</status>\\n</task-notification>\"",
            "\"origin\":{\"kind\":\"task-notification\"}");

    private const string TurnEnd = "{\"type\":\"system\",\"subtype\":\"turn_duration\",\"durationMs\":1200}";

    [Fact]
    public void A_finished_agent_with_a_background_shell_still_waits_for_instructions()
    {
        var session = new Session(Id);
        foreach (var line in new[] { BackgroundShell("t1", "b1"), TurnEnd })
        {
            foreach (var e in reader.Read(line)) session.Apply(e);
        }

        Assert.Equal(AttentionKind.Finished, session.Attention?.Kind);
        Assert.Null(session.CurrentTool);
    }

    [Fact]
    public void A_turn_that_ends_with_a_background_shell_keeps_its_finished_state()
    {
        Payloads(BackgroundShell("t1", "bjz6f6tf5"));

        var ended = Payloads(TurnEnd);
        Assert.Equal(
            [new AttentionRaised(AttentionKind.Finished, null)],
            ended);

        Assert.Contains(new BackgroundShellFinished("bjz6f6tf5"), Payloads(Notification("bjz6f6tf5")));
    }

    [Fact]
    public void A_background_agent_counts_the_same_way()
    {
        Payloads(BackgroundAgent("t1", "a62d9d7da16cf9918"));

        Assert.Contains(new ToolCallStarted("background:a62d9d7da16cf9918", Background, "waiting for a sub-agent it runs in the background"), Payloads(TurnEnd));
    }

    // The parent's log says when a sub-agent of the Agent tool ends, even one stopped before its last line (issue #30).

    [Fact]
    public void The_answer_of_a_sub_agent_finishes_that_sub_agent()
    {
        var events = reader.Read(User(
            "[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"content\":[{\"type\":\"text\",\"text\":\"The page says…\"}]}]",
            "\"toolUseResult\":{\"status\":\"completed\",\"agentId\":\"abc52e1554c14f6e0\",\"agentType\":\"web-fetch\"}"));

        var finished = Assert.Single(events, e => e.Payload is SubAgentFinished);
        Assert.Equal("abc52e1554c14f6e0", finished.AgentId);
        Assert.Equal(Id, finished.SessionId);
        Assert.All(events.Where(e => e.Payload is not SubAgentFinished), e => Assert.Null(e.AgentId));
    }

    [Fact]
    public void A_sub_agent_sent_to_the_background_finishes_with_its_notice_only()
    {
        Assert.DoesNotContain(reader.Read(BackgroundAgent("t1", "a62d9d7da16cf9918")), e => e.Payload is SubAgentFinished);
        Assert.DoesNotContain(reader.Read(Notification("bjz6f6tf5")), e => e.Payload is SubAgentFinished); // Not a sub-agent.

        var finished = Assert.Single(reader.Read(Notification("a62d9d7da16cf9918")), e => e.Payload is SubAgentFinished);
        Assert.Equal("a62d9d7da16cf9918", finished.AgentId);
    }

    [Fact]
    public void Once_every_background_task_has_finished_a_turn_end_is_simply_finished()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads(Notification("b1"));

        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
    }

    [Fact]
    public void A_background_task_the_agent_stopped_itself_is_not_waited_for()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads(BackgroundShell("t2", "b2"));
        Payloads(Assistant("m1", "[{\"type\":\"tool_use\",\"id\":\"t3\",\"name\":\"TaskStop\",\"input\":{\"task_id\":\"b1\"}}]"));
        Payloads(Stopped("t3"));
        Payloads(Assistant("m2", "[{\"type\":\"tool_use\",\"id\":\"t4\",\"name\":\"KillShell\",\"input\":{\"shell_id\":\"b2\"}}]"));
        Payloads(Stopped("t4"));

        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
    }

    [Fact]
    public void A_notice_queued_while_the_agent_works_also_ends_the_wait()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads("{\"type\":\"queue-operation\",\"operation\":\"enqueue\",\"content\":\"<task-notification>\\n<task-id>b1</task-id>\\n</task-notification>\"}");

        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
    }

    [Fact]
    public void A_task_stopped_after_its_wait_was_shown_ends_that_wait_too_Codex_review_of_152()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads(BackgroundShell("t2", "b2"));
        Payloads(TurnEnd);

        Payloads(Assistant("m1", "[{\"type\":\"tool_use\",\"id\":\"t3\",\"name\":\"TaskStop\",\"input\":{\"task_id\":\"b1\"}}]"));
        Assert.Contains(new BackgroundShellFinished("b1"), Payloads(Stopped("t3")));
        Payloads(Assistant("m2", "[{\"type\":\"tool_use\",\"id\":\"t4\",\"name\":\"KillShell\",\"input\":{\"shell_id\":\"b2\"}}]"));
        Assert.Contains(new BackgroundShellFinished("b2"), Payloads(Stopped("t4")));
    }

    [Fact]
    public void A_task_that_ends_within_its_turn_reports_no_wait_it_never_started_Codex_review_of_152()
    {
        Payloads(BackgroundShell("t1", "b1"));

        var noticed = Payloads("{\"type\":\"queue-operation\",\"operation\":\"enqueue\",\"content\":\"<task-notification>\\n<task-id>b1</task-id>\\n</task-notification>\"}");

        Assert.DoesNotContain(noticed, p => p is ToolCallFinished);
        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
    }

    [Fact]
    public void A_task_still_running_over_two_turns_is_one_wait_ended_once()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads(TurnEnd);
        Payloads(TurnEnd);

        var noticed = Payloads(Notification("b1"));

        Assert.Single(noticed.OfType<BackgroundShellFinished>(), c => c.Id == "b1");
        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
    }

    private static string Stopped(string toolUseId, bool failed = false) =>
        User($"[{{\"type\":\"tool_result\",\"tool_use_id\":\"{toolUseId}\",\"is_error\":{(failed ? "true" : "false")},\"content\":\"done\"}}]");

    [Fact]
    public void A_stop_that_failed_keeps_the_wait_Codex_review_of_152()
    {
        Payloads(BackgroundShell("t1", "b1"));
        Payloads(TurnEnd);
        Payloads(Assistant("m1", "[{\"type\":\"tool_use\",\"id\":\"t3\",\"name\":\"TaskStop\",\"input\":{\"task_id\":\"b1\"}}]"));

        Assert.DoesNotContain(new BackgroundShellFinished("b1"), Payloads(Stopped("t3", failed: true)));
        Assert.Equal([new AttentionRaised(AttentionKind.Finished, null)], Payloads(TurnEnd));
        Assert.Contains(new BackgroundShellFinished("b1"), Payloads(Notification("b1")));
    }

    [Fact]
    public void Two_shells_still_running_are_two_waits()
    {
        var first = Payloads(BackgroundShell("t1", "b1"));
        var second = Payloads(BackgroundShell("t2", "b2"));
        Assert.Contains(new BackgroundShellStarted("b1", "Background shell"), first);
        Assert.Contains(new BackgroundShellStarted("b2", "Background shell"), second);
    }

    private static string User(string content, string fields = "") =>
        $"{{\"type\":\"user\",\"timestamp\":\"{Time}\"{(fields.Length > 0 ? "," + fields : "")},\"message\":{{\"role\":\"user\",\"content\":{content}}}}}";

    private static string Assistant(
        string messageId,
        string content,
        string model = "claude-x",
        string? usage = null,
        string extra = "") =>
        $"{{\"type\":\"assistant\",\"timestamp\":\"{Time}\"{extra},\"message\":{{\"id\":\"{messageId}\",\"model\":\"{model}\"," +
        $"\"content\":{content}{(usage is null ? "" : ",\"usage\":" + usage)}}}}}";

    private static string Text(string text) => $"[{{\"type\":\"text\",\"text\":\"{text}\"}}]";
}
