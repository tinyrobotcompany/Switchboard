using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Tests.Codex;

/// <summary>
/// Codex asks Simon with request_user_input_async (issue #51): the call is accepted at once and the agent may work on,
/// so the question waits until Simon's next message, and a turn that ends with it unanswered waits for him, not done.
/// The shapes are those of Simon's own rollouts, 2026-12-03 to 2026-12-11.
/// </summary>
public sealed class CodexQuestionTests
{
    private const string Id = "019b0000-0000-7000-8000-000000000051";
    private static int second;

    private static string Line(string type, object payload) => JsonSerializer.Serialize(new
    {
        timestamp = $"2026-12-11T06:52:{second++ % 60:00}Z",
        type,
        payload,
    });

    private static string Ask(params string[] titles) => Line("response_item", new
    {
        type = "function_call",
        name = "request_user_input_async",
        call_id = "q1",
        arguments = JsonSerializer.Serialize(new { questions = titles.Select(title => new { title, options = Array.Empty<object>() }) }),
    });

    private static readonly string Accepted = Line("response_item", new { type = "function_call_output", call_id = "q1", output = """{"accepted":true}""" });
    private static readonly string Exec = Line("response_item", new { type = "custom_tool_call", name = "exec", call_id = "c2", input = "ls" });
    private static readonly string ExecDone = Line("response_item", new { type = "custom_tool_call_output", call_id = "c2", output = "done" });
    private static readonly string TurnEnds = Line("event_msg", new { type = "task_complete" });
    private static readonly string SimonAnswers = Line("response_item", new
    {
        type = "message",
        role = "user",
        content = new[] { new { type = "input_text", text = "Use the smaller model." } },
    });

    private static Session Read(params string[] lines)
    {
        var reader = new CodexRolloutReader(Id, git: null, approvals: null);
        var session = new Session(Id);
        foreach (var e in lines.SelectMany(reader.Read))
        {
            session.Apply(e);
        }

        return session;
    }

    [Fact]
    public void A_question_waits_for_Simon_once_it_is_asked()
    {
        var session = Read(Ask("Which model should the pilot use?"), Accepted);

        Assert.Equal(new Attention(AttentionKind.QuestionToSimon, "Which model should the pilot use?"), session.ToSnapshot().Attention);
    }

    [Fact]
    public void A_turn_that_ends_with_the_question_unanswered_waits_for_Simon_not_finished()
    {
        var session = Read(Ask("Which model should the pilot use?"), Accepted, Exec, ExecDone, TurnEnds);

        Assert.Equal(new Attention(AttentionKind.QuestionToSimon, "Which model should the pilot use?"), session.ToSnapshot().Attention);
    }

    [Fact]
    public void Several_questions_are_all_shown()
    {
        var session = Read(Ask("Which model?", "What budget?"), Accepted);

        Assert.Equal("Which model?\nWhat budget?", session.ToSnapshot().Attention?.Detail);
    }

    [Fact]
    public void A_question_whose_arguments_cannot_be_read_still_waits_for_Simon()
    {
        var unreadable = Ask("x").Replace("questions", "asks", StringComparison.Ordinal);

        Assert.Equal(new Attention(AttentionKind.QuestionToSimon, "Codex asks you a question."), Read(unreadable, Accepted).ToSnapshot().Attention);
    }

    [Fact]
    public void An_answer_from_Simon_clears_the_question_at_once()
    {
        Assert.Null(Read(Ask("Which model should the pilot use?"), Accepted, SimonAnswers).ToSnapshot().Attention);
    }

    [Theory]
    [InlineData("""{"accepted":false}""")]
    [InlineData("not json")]
    [InlineData("""{"error":"no user present"}""")]
    public void A_question_Codex_did_not_accept_does_not_wait_for_Simon(string output)
    {
        var refused = Line("response_item", new { type = "function_call_output", call_id = "q1", output });

        Assert.Equal(AttentionKind.Finished, Read(Ask("Which model?"), refused, TurnEnds).ToSnapshot().Attention?.Kind);
    }

    [Fact]
    public void An_output_that_is_not_text_ends_the_call_and_does_not_wait_for_Simon()
    {
        var listed = Line("response_item", new { type = "function_call_output", call_id = "q1", output = new[] { new { type = "input_text", text = "accepted" } } });
        var session = Read(Ask("Which model?"), listed, TurnEnds);

        Assert.Equal(AttentionKind.Finished, session.ToSnapshot().Attention?.Kind);
        Assert.Null(session.ToSnapshot().CurrentTool);
    }

    [Fact]
    public void Once_Simon_answers_the_turn_ends_finished()
    {
        var session = Read(Ask("Which model should the pilot use?"), Accepted, SimonAnswers, TurnEnds);

        Assert.Equal(AttentionKind.Finished, session.ToSnapshot().Attention?.Kind);
    }
}
