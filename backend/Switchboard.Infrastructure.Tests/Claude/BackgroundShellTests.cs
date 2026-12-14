using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Tests.Claude;

public sealed class BackgroundShellTests
{
    private readonly ClaudeTranscriptReader reader = new("s1");
    private readonly Session session = new("s1");

    private void Read(string line)
    {
        foreach (var e in reader.Read(line)) session.Apply(e);
    }

    private void Start(string id, string command = "sleep 600")
    {
        Read($$$"""{"type":"assistant","message":{"content":[{"type":"tool_use","id":"{{{id}}}","name":"Bash","input":{"command":"{{{command}}}"}}]}}""");
        Read($$$"""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"{{{id}}}","content":"backgrounded"}]},"toolUseResult":{"backgroundTaskId":"{{{id}}}"}}""");
    }

    [Fact]
    public void Shells_survive_turns_and_questions_and_end_independently()
    {
        Start("b1");
        Start("b2", "npm run dev");
        Read("""{"type":"system","subtype":"turn_duration"}""");
        Assert.Equal(2, session.ToSnapshot().BackgroundShells!.Count);
        Assert.Equal(AttentionKind.Finished, session.Attention?.Kind);
        Assert.Null(session.CurrentTool);
        session.Apply(new("s1", null, null, "", new AttentionRaised(AttentionKind.QuestionToSimon, "Merge?")));
        Read("""{"type":"queue-operation","operation":"enqueue","content":"<task-notification><task-id>b1</task-id><status>completed</status></task-notification>"}""");
        Assert.Equal(AttentionKind.QuestionToSimon, session.Attention?.Kind);
        Assert.Equal(new BackgroundShell("b2", "npm run dev"), Assert.Single(session.ToSnapshot().BackgroundShells!));
        Read("""{"type":"user","message":{"content":"Next instruction"}}""");
        Assert.Single(session.ToSnapshot().BackgroundShells!);
    }

    [Fact]
    public void Repeated_start_is_idempotent_and_unknown_end_does_not_remove_other_shells()
    {
        Start("b1");
        Start("b1");
        Read("""{"type":"queue-operation","operation":"enqueue","content":"<task-notification><task-id>other</task-id></task-notification>"}""");
        Assert.Single(session.ToSnapshot().BackgroundShells!);
        Assert.Empty(session.Restarted().ToSnapshot().BackgroundShells!);
    }
}
