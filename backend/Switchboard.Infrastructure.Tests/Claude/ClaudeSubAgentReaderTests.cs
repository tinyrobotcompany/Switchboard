using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Tests.Claude;

/// <summary>A sub-agent's own log (<c>&lt;session&gt;/subagents/…/agent-&lt;id&gt;.jsonl</c>), read for its parent session (issue #30).</summary>
public sealed class ClaudeSubAgentReaderTests
{
    private const string Session = "s-1";
    private const string Agent = "a0fc37bf721408392";
    private const string Time = "2026-12-10T11:40:00.000Z";

    private const string WorkflowMeta =
        "{\"agentType\":\"workflow-subagent\",\"isBuiltIn\":true,\"description\":\"judge:0\",\"workflowPhase\":\"Judge\"," +
        "\"model\":\"claude-opus-5-5\",\"inWorkflowRun\":true}";

    private string? meta = WorkflowMeta;
    private int metaReads;

    private ClaudeSubAgentReader Reader(string? workflowRunId = "wf_5e081a67-ab2", string? workflowName = "skill-audit") =>
        new(Session, new SubAgentLog(Agent, workflowRunId, workflowName), () =>
        {
            metaReads++;
            return meta;
        });

    private static string Line(string body) =>
        $"{{\"isSidechain\":true,\"agentId\":\"{Agent}\",\"sessionId\":\"{Session}\",\"timestamp\":\"{Time}\",{body}}}";

    private static string Assistant(string content, string stopReason) => Line(
        $"\"type\":\"assistant\",\"message\":{{\"id\":\"m-{Guid.NewGuid():N}\",\"role\":\"assistant\",\"model\":\"claude-opus-5-5\"," +
        $"\"stop_reason\":\"{stopReason}\",\"content\":{content}}}");

    private static readonly string Prompt = Line("\"type\":\"user\",\"cwd\":\"/repo\",\"gitBranch\":\"main\",\"message\":{\"role\":\"user\",\"content\":\"Judge the answers.\"}");

    [Fact]
    public void Its_lines_belong_to_the_sub_agent_of_the_parent_session()
    {
        var reader = Reader();

        var events = reader.Read(Prompt).Concat(reader.Read(Assistant(
            "[{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"Read\",\"input\":{\"file_path\":\"/repo/a.md\"}}]", "tool_use"))).ToList();

        Assert.All(events, e => Assert.Equal(Session, e.SessionId));
        Assert.All(events, e => Assert.Equal(Agent, e.AgentId));
        Assert.Contains(events, e => e.Payload is MessageAdded { Role: MessageRole.User, Text: "Judge the answers." });
        Assert.Contains(events, e => e.Payload is ToolCallStarted { ToolName: "Read" });
        Assert.DoesNotContain(events, e => e.Payload is IgnoredLine { LineType: "sidechain" });
    }

    [Fact]
    public void It_is_described_once_from_its_meta_file_and_the_workflow_it_runs_in()
    {
        var reader = Reader();

        var first = reader.Read(Prompt);
        var second = reader.Read(Prompt);

        Assert.Equal(
            new SubAgentStarted("judge:0", "workflow-subagent", "claude-opus-5-5", null, "wf_5e081a67-ab2", "Judge", "skill-audit"),
            first[0].Payload);
        Assert.Equal(DateTimeOffset.Parse(Time), first[0].Timestamp);
        Assert.DoesNotContain(second, e => e.Payload is SubAgentStarted);
        Assert.Equal(1, metaReads);
    }

    [Fact]
    public void A_sub_agent_of_the_Agent_tool_is_described_without_a_workflow()
    {
        meta = "{\"agentType\":\"web-fetch\",\"description\":\"Read React error 608\",\"model\":\"claude-haiku-5-5\",\"finished\":true}";

        var started = Reader(workflowRunId: null, workflowName: null).Read(Prompt)[0].Payload;

        Assert.Equal(new SubAgentStarted("Read React error 608", "web-fetch", "claude-haiku-5-5", null, null, null, null), started);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"description\":42}")]
    public void Without_a_readable_meta_file_it_is_described_once_one_appears(string? unreadable)
    {
        meta = unreadable;
        var reader = Reader();

        Assert.DoesNotContain(reader.Read(Prompt), e => e.Payload is SubAgentStarted);
        meta = WorkflowMeta;

        Assert.Contains(reader.Read(Prompt), e => e.Payload is SubAgentStarted { Description: "judge:0" });
    }

    [Fact]
    public void A_meta_file_written_after_its_last_line_describes_it_without_another_line()
    {
        // Codex review of #154: the log may be read in full before its meta file is written.
        meta = null;
        var reader = Reader();
        reader.Read(Prompt);
        Assert.Empty(reader.Refresh());
        meta = WorkflowMeta;

        var started = Assert.Single(reader.Refresh());

        Assert.Equal(Agent, started.AgentId);
        Assert.Equal(Session, started.SessionId);
        Assert.IsType<SubAgentStarted>(started.Payload);
        Assert.Empty(reader.Refresh());
        Assert.DoesNotContain(reader.Read(Prompt), e => e.Payload is SubAgentStarted);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_blank_workflow_run_or_name_from_the_folders_is_unknown(string blank)
    {
        // Codex review of #154: a path-derived value must never be refused by the session model.
        var log = new SubAgentLog(Agent, blank, blank);

        Assert.Null(log.WorkflowRunId);
        Assert.Null(log.WorkflowName);
        Assert.Contains(new ClaudeSubAgentReader(Session, log, () => meta).Read(Prompt), e => e.Payload is SubAgentStarted { WorkflowRunId: null });
    }

    [Fact]
    public void A_meta_file_with_blank_details_describes_it_with_what_it_has()
    {
        meta = "{\"description\":\"\",\"agentType\":\" \",\"model\":\"\"}";

        var started = Assert.IsType<SubAgentStarted>(Reader(workflowRunId: null, workflowName: null).Read(Prompt)[0].Payload);

        Assert.Equal("", started.Description);
        Assert.Null(started.AgentType);
        Assert.Null(started.Model);
    }

    [Fact]
    public void Its_final_answer_finishes_it()
    {
        var reader = Reader();
        reader.Read(Prompt);

        Assert.Equal(new SubAgentFinished(), reader.Read(Assistant("[{\"type\":\"text\",\"text\":\"Done.\"}]", "end_turn"))[^1].Payload);
    }

    [Fact]
    public void Its_structured_output_finishes_a_workflow_agent()
    {
        var reader = Reader();
        reader.Read(Prompt);

        var events = reader.Read(Line("\"type\":\"attachment\",\"attachment\":{\"type\":\"structured_output\",\"data\":{\"ok\":true}}"));

        Assert.Equal(new SubAgentFinished(), events[^1].Payload);
        Assert.All(events, e => Assert.Equal(Agent, e.AgentId));
    }

    [Theory]
    [InlineData("SubagentHandback")]
    [InlineData("StructuredOutput")]
    public void Handing_back_its_report_finishes_it(string tool)
    {
        var reader = Reader();
        reader.Read(Prompt);

        var events = reader.Read(Assistant($"[{{\"type\":\"tool_use\",\"id\":\"t9\",\"name\":\"{tool}\",\"input\":{{}}}}]", "tool_use"));

        Assert.Equal(new SubAgentFinished(), events[^1].Payload);
    }

    [Theory]
    [InlineData("tool_use")]
    [InlineData("max_tokens")]
    public void A_reply_that_goes_on_does_not_finish_it(string stopReason)
    {
        var reader = Reader();
        reader.Read(Prompt);

        Assert.DoesNotContain(
            reader.Read(Assistant("[{\"type\":\"text\",\"text\":\"Next, end_turn and structured_output in text.\"}]", stopReason)),
            e => e.Payload is SubAgentFinished);
        Assert.DoesNotContain(
            reader.Read(Line("\"type\":\"attachment\",\"attachment\":{\"type\":\"hook_success\",\"note\":\"structured_output\"}")),
            e => e.Payload is SubAgentFinished);
    }

    [Fact]
    public void Its_title_does_not_rename_the_parent_session()
    {
        var events = Reader().Read(Line("\"type\":\"ai-title\",\"aiTitle\":\"Sub-agent title\""));

        Assert.DoesNotContain(events, e => e.Payload is TitleChanged);
        Assert.Contains(events, e => e.Payload is IgnoredLine { LineType: "ai-title" });
    }

    [Fact]
    public void An_unreadable_line_is_kept_as_unrecognised_for_the_sub_agent()
    {
        meta = null;
        var events = Reader().Read("not json");

        Assert.Equal(Agent, Assert.Single(events).AgentId);
        Assert.IsType<UnrecognisedLine>(events[0].Payload);
    }

    [Fact]
    public void A_reader_needs_the_sub_agent_and_its_meta_file()
    {
        Assert.Throws<ArgumentException>(() => new ClaudeSubAgentReader(" ", new SubAgentLog(Agent, null, null), () => null));
        Assert.Throws<ArgumentException>(() => new SubAgentLog(" ", null, null));
        Assert.Throws<ArgumentNullException>(() => new ClaudeSubAgentReader(Session, null!, () => null));
        Assert.Throws<ArgumentNullException>(() => new ClaudeSubAgentReader(Session, new SubAgentLog(Agent, null, null), null!));
    }
}
