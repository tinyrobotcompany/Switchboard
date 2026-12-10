using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Tests.Codex;

public sealed class CodexRolloutReaderTests
{
    private const string SessionId = "rollout-1";
    private const string Time = "2026-12-01T18:47:53.359Z";

    private static string Line(string type, string payload) =>
        $$"""{"timestamp":"{{Time}}","type":"{{type}}","payload":{{payload}}}""";

    private static string EventMsg(string payload) => Line("event_msg", payload);

    private static string ResponseItem(string payload) => Line("response_item", payload);

    private static SessionEvent ReadOne(string line, CodexRolloutReader? reader = null) =>
        Assert.Single((reader ?? new CodexRolloutReader(SessionId)).Read(line));

    private static EventPayload PayloadOf(string line, CodexRolloutReader? reader = null) => ReadOne(line, reader).Payload;

    private static string UnrecognisedReason(string line) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(line)).Reason;

    [Fact]
    public void The_session_id_is_required()
    {
        Assert.ThrowsAny<ArgumentException>(() => new CodexRolloutReader(" "));
    }

    [Fact]
    public void An_event_keeps_the_session_id_the_whole_line_and_its_timestamp()
    {
        var line = Line("world_state", "\"[elided]\"");

        var e = ReadOne(line);

        Assert.Equal(SessionId, e.SessionId);
        Assert.Null(e.AgentId);
        Assert.Equal(line, e.Raw);
        Assert.Equal(DateTimeOffset.Parse(Time), e.Timestamp);
    }

    [Fact]
    public void A_line_without_a_readable_timestamp_has_none()
    {
        var e = ReadOne("""{"timestamp":"yesterday","type":"world_state","payload":"[elided]"}""");

        Assert.Null(e.Timestamp);
        Assert.IsType<IgnoredLine>(e.Payload);
    }

    [Fact]
    public void Session_meta_starts_a_codex_session_in_its_directory_and_branch()
    {
        var payload = PayloadOf(Line("session_meta", """{"cwd":"/Users/example/demo/.worktrees/x","git":{"branch":"feature/x","commit_hash":"abc"}}"""));

        Assert.Equal(new SessionStarted(AgentKind.Codex, "/Users/example/demo/.worktrees/x", "feature/x"), payload);
    }

    [Fact]
    public void Session_meta_without_git_has_no_branch()
    {
        var payload = PayloadOf(Line("session_meta", """{"cwd":"/Users/example/demo"}"""));

        Assert.Equal(new SessionStarted(AgentKind.Codex, "/Users/example/demo", null), payload);
    }

    [Fact]
    public void Session_meta_without_a_directory_is_unrecognised()
    {
        Assert.Contains("cwd", UnrecognisedReason(Line("session_meta", """{"git":{"branch":"main"}}""")));
    }

    [Fact]
    public void Turn_context_changes_the_model_only_when_it_differs()
    {
        var reader = new CodexRolloutReader(SessionId);
        var first = Line("turn_context", """{"model":"gpt-a"}""");
        var second = Line("turn_context", """{"model":"gpt-b"}""");

        Assert.Equal(new ModelChanged("gpt-a"), PayloadOf(first, reader));
        Assert.Equal(new IgnoredLine("turn_context"), PayloadOf(first, reader));
        Assert.Equal(new ModelChanged("gpt-b"), PayloadOf(second, reader));
    }

    [Fact]
    public void Turn_context_without_a_model_is_unrecognised()
    {
        Assert.Contains("model", UnrecognisedReason(Line("turn_context", """{"cwd":"/x"}""")));
    }

    [Fact]
    public void A_user_message_is_added_with_its_text()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"message","role":"user","content":[{"type":"input_text","text":"Run ls"}],
             "internal_chat_message_metadata_passthrough":{"content_item_metadata":[{"provenance":{"type":"user"}}]}}
            """));

        Assert.Equal(new MessageAdded(MessageRole.User, "Run ls"), payload);
    }

    [Fact]
    public void An_assistant_message_joins_its_text_parts()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"message","role":"assistant","content":[{"type":"output_text","text":"one"},{"type":"output_text","text":"two"}]}
            """));

        Assert.Equal(new MessageAdded(MessageRole.Assistant, "one\ntwo"), payload);
    }

    [Fact]
    public void A_developer_message_is_ignored()
    {
        var payload = PayloadOf(ResponseItem("""{"type":"message","role":"developer","content":[{"type":"input_text","text":"rules"}]}"""));

        Assert.Equal(new IgnoredLine("response_item/message"), payload);
    }

    [Fact]
    public void A_user_message_whose_parts_all_come_from_the_harness_is_ignored()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"message","role":"user","content":[{"type":"input_text","text":"# AGENTS.md"},{"type":"input_text","text":"<environment_context/>"}],
             "internal_chat_message_metadata_passthrough":{"content_item_metadata":[{"provenance":{"type":"agents_md"}},{"provenance":{"type":"harness"}}]}}
            """));

        Assert.Equal(new IgnoredLine("response_item/message"), payload);
    }

    [Fact]
    public void Only_the_parts_the_user_typed_are_kept()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"message","role":"user","content":[{"type":"input_text","text":"<environment_context/>"},{"type":"input_text","text":"hello"}],
             "internal_chat_message_metadata_passthrough":{"content_item_metadata":[{"provenance":{"type":"harness"}},{"provenance":{"type":"user"}}]}}
            """));

        Assert.Equal(new MessageAdded(MessageRole.User, "hello"), payload);
    }

    [Theory]
    [InlineData("<environment_context>\n  <cwd>/x</cwd>\n</environment_context>")]
    [InlineData("<user_instructions>be brief</user_instructions>")]
    [InlineData("# AGENTS.md instructions for /x\n\nrules")]
    public void Without_provenance_injected_context_is_recognised_by_its_marker(string text)
    {
        var line = ResponseItem($$"""{"type":"message","role":"user","content":[{"type":"input_text","text":{{System.Text.Json.JsonSerializer.Serialize(text)}}}]}""");

        Assert.Equal(new IgnoredLine("response_item/message"), PayloadOf(line));
    }

    [Fact]
    public void A_message_with_an_unknown_role_is_unrecognised()
    {
        Assert.Contains("role", UnrecognisedReason(ResponseItem("""{"type":"message","role":"system","content":[]}""")));
    }

    [Fact]
    public void A_custom_exec_call_starts_a_tool_call_summarised_by_its_command()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"custom_tool_call","call_id":"call_1","name":"exec","input":"text(await tools.exec_command({cmd:\"git status --short\",max_output_tokens:1000}));\n"}
            """));

        Assert.Equal(new ToolCallStarted("call_1", "exec", "git status --short"), payload);
    }

    [Fact]
    public void A_custom_call_without_a_known_command_is_summarised_by_its_first_input_line()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"custom_tool_call","call_id":"call_1","name":"exec","input":"const x = 1;\ntext(x);"}
            """));

        Assert.Equal(new ToolCallStarted("call_1", "exec", "const x = 1;"), payload);
    }

    [Fact]
    public void An_apply_patch_call_is_summarised_by_its_file_path()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"custom_tool_call","call_id":"call_2","name":"apply_patch","input":"*** Begin Patch\n*** Update File: src/app.cs\n@@\n-a\n+b\n*** End Patch"}
            """));

        Assert.Equal(new ToolCallStarted("call_2", "apply_patch", "src/app.cs"), payload);
    }

    [Fact]
    public void A_shell_function_call_is_summarised_by_its_command()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"function_call","call_id":"call_3","name":"shell","arguments":"{\"command\":[\"bash\",\"-lc\",\"ls -la\\necho done\"]}"}
            """));

        Assert.Equal(new ToolCallStarted("call_3", "shell", "bash -lc ls -la"), payload);
    }

    [Theory]
    [InlineData("""{\"cmd\":\"npm test\"}""", "npm test")]
    [InlineData("""{\"path\":\"/x/a.txt\"}""", "/x/a.txt")]
    [InlineData("""{\"file_path\":\"/x/b.txt\"}""", "/x/b.txt")]
    [InlineData("""{\"pattern\":\"TODO\",\"path\":\"/x\"}""", "TODO")]
    [InlineData("""{\"query\":\"weather\"}""", "")]
    [InlineData("""not json""", "")]
    public void A_function_call_is_summarised_by_its_command_path_or_pattern(string arguments, string summary)
    {
        var payload = PayloadOf(ResponseItem($$"""{"type":"function_call","call_id":"c","name":"tool","arguments":"{{arguments}}"}"""));

        Assert.Equal(new ToolCallStarted("c", "tool", summary), payload);
    }

    [Fact]
    public void A_summary_is_cut_to_200_characters()
    {
        var command = new string('a', 250);
        var payload = PayloadOf(ResponseItem($$"""{"type":"function_call","call_id":"c","name":"shell","arguments":"{\"cmd\":\"{{command}}\"}"}"""));

        Assert.Equal(200, Assert.IsType<ToolCallStarted>(payload).Summary.Length);
    }

    [Fact]
    public void A_tool_call_without_an_id_is_unrecognised()
    {
        Assert.Contains("call_id", UnrecognisedReason(ResponseItem("""{"type":"custom_tool_call","name":"exec","input":"x"}""")));
    }

    [Fact]
    public void A_successful_custom_tool_output_finishes_the_call()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"custom_tool_call_output","call_id":"call_1","output":[{"type":"input_text","text":"Script completed\n"},{"type":"input_text","text":"{\"exit_code\":0,\"output\":\"a\\n\"}"}]}
            """));

        Assert.Equal(new ToolCallFinished("call_1", false), payload);
    }

    [Fact]
    public void A_custom_tool_output_with_a_non_zero_exit_code_failed()
    {
        var payload = PayloadOf(ResponseItem("""
            {"type":"custom_tool_call_output","call_id":"call_1","output":[{"type":"input_text","text":"{\"exit_code\":2,\"output\":\"no such file\"}"}]}
            """));

        Assert.Equal(new ToolCallFinished("call_1", true), payload);
    }

    [Theory]
    [InlineData("""{\"output\":\"ok\",\"metadata\":{\"exit_code\":0}}""", false)]
    [InlineData("""{\"output\":\"bad\",\"metadata\":{\"exit_code\":1}}""", true)]
    [InlineData("""Exit code: 0\nWall time: 1s\nOutput:\nok""", false)]
    [InlineData("""Exit code: 127\nOutput:\nnot found""", true)]
    [InlineData("""plain text""", false)]
    public void A_function_call_output_reports_its_exit_code(string output, bool failed)
    {
        var payload = PayloadOf(ResponseItem($$"""{"type":"function_call_output","call_id":"c","output":"{{output}}"}"""));

        Assert.Equal(new ToolCallFinished("c", failed), payload);
    }

    [Fact]
    public void A_function_call_output_marked_unsuccessful_failed()
    {
        var payload = PayloadOf(ResponseItem("""{"type":"function_call_output","call_id":"c","output":{"content":"denied","success":false}}"""));

        Assert.Equal(new ToolCallFinished("c", true), payload);
    }

    [Fact]
    public void Token_count_adds_the_turn_increment_with_cached_input_split_out()
    {
        var payload = PayloadOf(EventMsg("""
            {"type":"token_count","info":{
              "total_token_usage":{"input_tokens":55348,"cached_input_tokens":27520,"cache_write_input_tokens":0,"output_tokens":50,"reasoning_output_tokens":4,"total_tokens":55398},
              "last_token_usage":{"input_tokens":27725,"cached_input_tokens":27520,"cache_write_input_tokens":100,"output_tokens":9,"reasoning_output_tokens":4,"total_tokens":27734}}}
            """));

        Assert.Equal(new TokensUsed(new TokenUsage(105, 9, 27520, 100, 4)), payload);
        Assert.Equal(27734, ((TokensUsed)payload).Usage.Total);
    }

    [Fact]
    public void Token_count_without_cache_fields_counts_all_input_as_new()
    {
        var payload = PayloadOf(EventMsg("""{"type":"token_count","info":{"last_token_usage":{"input_tokens":10,"output_tokens":2}}}"""));

        Assert.Equal(new TokensUsed(new TokenUsage(10, 2, 0, 0, 0)), payload);
    }

    [Fact]
    public void Token_count_without_usage_info_is_ignored()
    {
        Assert.Equal(new IgnoredLine("event_msg/token_count"), PayloadOf(EventMsg("""{"type":"token_count","info":null,"rate_limits":"[elided]"}""")));
    }

    [Fact]
    public void Token_count_whose_cached_part_exceeds_the_input_is_unrecognised()
    {
        var line = EventMsg("""{"type":"token_count","info":{"last_token_usage":{"input_tokens":1,"cached_input_tokens":5,"output_tokens":2}}}""");

        Assert.IsType<UnrecognisedLine>(PayloadOf(line));
    }

    [Fact]
    public void A_token_usage_record_repeats_token_count_and_is_ignored()
    {
        var payload = PayloadOf(Line("token_usage_record", """{"usage":{"input_tokens":10,"output_tokens":2}}"""));

        Assert.Equal(new IgnoredLine("token_usage_record"), payload);
    }

    [Fact]
    public void Task_complete_raises_finished()
    {
        Assert.Equal(new AttentionRaised(AttentionKind.Finished, null), PayloadOf(EventMsg("""{"type":"task_complete","last_agent_message":"done"}""")));
    }

    [Fact]
    public void Turn_aborted_finishes_the_turn_with_its_reason()
    {
        Assert.Equal(new AttentionRaised(AttentionKind.Finished, "interrupted"), PayloadOf(EventMsg("""{"type":"turn_aborted","reason":"interrupted"}""")));
    }

    [Fact]
    public void An_error_event_raises_an_error_with_its_message()
    {
        Assert.Equal(new AttentionRaised(AttentionKind.Error, "stream disconnected"), PayloadOf(EventMsg("""{"type":"error","message":"stream disconnected"}""")));
    }

    [Theory]
    [InlineData("event_msg", """{"type":"task_started"}""", "event_msg/task_started")]
    [InlineData("event_msg", """{"type":"item_completed"}""", "event_msg/item_completed")]
    [InlineData("event_msg", """{"type":"thread_settings_applied"}""", "event_msg/thread_settings_applied")]
    [InlineData("response_item", """{"type":"reasoning"}""", "response_item/reasoning")]
    [InlineData("response_item", """{"type":"additional_tools","elided":true}""", "response_item/additional_tools")]
    [InlineData("world_state", "\"[elided]\"", "world_state")]
    public void Known_internal_lines_are_ignored(string type, string payload, string lineType)
    {
        Assert.Equal(new IgnoredLine(lineType), PayloadOf(Line(type, payload)));
    }

    [Theory]
    [InlineData("""{"timestamp":"2026-12-01T18:47:53Z","type":"session_meta","payload":{"cwd":"/x""", "JSON")]
    [InlineData("""not json at all""", "JSON")]
    [InlineData("", "JSON")]
    [InlineData("""[1,2]""", "object")]
    [InlineData("""{"payload":{}}""", "type")]
    [InlineData("""{"type":"session_meta"}""", "payload")]
    [InlineData("""{"type":"brand_new_line","payload":{}}""", "brand_new_line")]
    [InlineData("""{"type":"event_msg","payload":{"type":"brand_new_event"}}""", "event_msg/brand_new_event")]
    [InlineData("""{"type":"response_item","payload":{}}""", "response_item")]
    public void A_line_that_cannot_be_read_is_unrecognised_with_a_reason(string line, string reasonPart)
    {
        var e = ReadOne(line);

        Assert.Contains(reasonPart, Assert.IsType<UnrecognisedLine>(e.Payload).Reason);
        Assert.Equal(line, e.Raw);
    }

    [Fact]
    public void A_field_of_the_wrong_kind_is_unrecognised()
    {
        Assert.IsType<UnrecognisedLine>(PayloadOf(Line("session_meta", """{"cwd":42}""")));
        Assert.IsType<UnrecognisedLine>(PayloadOf(Line("turn_context", """{"model":"   "}""")));
    }

    [Fact]
    public void A_valid_line_after_a_bad_one_is_read_normally()
    {
        var reader = new CodexRolloutReader(SessionId);

        Assert.IsType<UnrecognisedLine>(PayloadOf("""{"type":"session_meta","payload":{"cw""", reader));
        Assert.Equal(new SessionStarted(AgentKind.Codex, "/x", null), PayloadOf(Line("session_meta", """{"cwd":"/x"}"""), reader));
    }

    [Fact]
    public void A_null_line_is_a_programming_error()
    {
        Assert.Throws<ArgumentNullException>(() => new CodexRolloutReader(SessionId).Read(null!));
    }

    // Review findings (workflow verifier and Codex review, PR #71)

    [Theory]
    [InlineData("""{"timestamp":"\ud800","type":"event_msg","payload":{"type":"task_complete"}}""")]
    [InlineData("""{"timestamp":"2026-12-01T18:47:53Z","type":"session_meta","payload":{"cwd":"\ud800"}}""")]
    [InlineData("""{"timestamp":"2026-12-01T18:47:53Z","type":"response_item","payload":{"type":"function_call","call_id":"c","name":"shell","arguments":"{\"cmd\":\"\\ud800\"}"}}""")]
    public void A_lone_surrogate_never_throws(string line)
    {
        var events = new CodexRolloutReader(SessionId).Read(line);
        var only = Assert.Single(events);
        Assert.Equal(line, only.Raw);
    }

    [Fact]
    public void A_repeated_token_count_is_not_counted_twice()
    {
        var reader = new CodexRolloutReader(SessionId);
        var line = EventMsg("""
            {"type":"token_count","info":{
              "total_token_usage":{"input_tokens":100,"output_tokens":5,"total_tokens":105},
              "last_token_usage":{"input_tokens":100,"output_tokens":5,"total_tokens":105}}}
            """);
        Assert.IsType<TokensUsed>(PayloadOf(line, reader));
        Assert.Equal(new IgnoredLine("event_msg/token_count"), PayloadOf(line, reader));
    }

    [Theory]
    [InlineData("""{"type":"message","role":"assistant"}""")]
    [InlineData("""{"type":"message","role":"assistant","content":"text"}""")]
    [InlineData("""{"type":"message","role":"assistant","content":[{"type":"output_text"}]}""")]
    [InlineData("""{"type":"message","role":"user","content":[{"type":"input_text","text":3}]}""")]
    public void A_message_with_missing_or_mistyped_content_is_unrecognised(string payload) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem(payload)));

    [Fact]
    public void Parts_that_are_not_text_are_skipped()
    {
        var payload = PayloadOf(ResponseItem("""{"type":"message","role":"assistant","content":[{"type":"output_image"},{"type":"output_text","text":"hi"}]}"""));
        Assert.Equal(new MessageAdded(MessageRole.Assistant, "hi"), payload);
    }

    [Theory]
    [InlineData("custom_tool_call_output")]
    [InlineData("function_call_output")]
    public void A_tool_output_without_its_output_is_unrecognised(string type) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem($$"""{"type":"{{type}}","call_id":"c1"}""")));

    [Theory]
    [InlineData("""{"content_item_metadata":{}}""")]
    [InlineData("""{"content_item_metadata":"x"}""")]
    [InlineData(""""x"""")]
    public void Malformed_provenance_is_unrecognised_not_guessed(string passthrough) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem(
            $$"""{"type":"message","role":"user","content":[{"type":"input_text","text":"hello"}],"internal_chat_message_metadata_passthrough":{{passthrough}}}""")));

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""[{"provenance":{"type":"user"}}]""")]
    public void Provenance_that_does_not_cover_every_text_part_is_unrecognised(string items) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem(
            """{"type":"message","role":"user","content":[{"type":"input_text","text":"a"},{"type":"input_text","text":"b"}],"internal_chat_message_metadata_passthrough":{"content_item_metadata":""" + items + "}}")));

    [Theory]
    [InlineData("""{"exit_code":"1"}""")]
    [InlineData("""{"metadata":{"exit_code":"1"}}""")]
    [InlineData("""{"success":"false"}""")]
    [InlineData("""{"exit_code":1.5}""")]
    public void A_mistyped_failure_field_from_Codex_is_unrecognised(string output) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem(
            $$"""{"type":"function_call_output","call_id":"c1","output":{{output}}}""")));

    [Fact]
    public void A_program_printing_odd_status_fields_is_still_its_output()
    {
        var output = JsonSerializer.Serialize(JsonSerializer.Serialize(new { exit_code = 0, content = """{"success":"no"}""" }));
        Assert.Equal(new ToolCallFinished("c1", false), PayloadOf(ResponseItem(
            $$"""{"type":"function_call_output","call_id":"c1","output":{{output}}}""")));
    }

    [Theory]
    [InlineData("""[{"provenance":{"type":"user"}},{}]""")]
    [InlineData("""[{"provenance":{"type":"user"}},{"provenance":{}}]""")]
    public void A_text_part_without_its_provenance_type_is_unrecognised(string items) =>
        Assert.IsType<UnrecognisedLine>(PayloadOf(ResponseItem(
            """{"type":"message","role":"user","content":[{"type":"input_text","text":"a"},{"type":"input_text","text":"b"}],"internal_chat_message_metadata_passthrough":{"content_item_metadata":""" + items + "}}")));
}
