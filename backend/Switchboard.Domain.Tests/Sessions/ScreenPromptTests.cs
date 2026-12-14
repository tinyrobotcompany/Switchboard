using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

/// <summary>What the agent's screen shows (ADR-0008): an approval needs Simon, and work shown there is work.</summary>
public sealed class ScreenPromptTests
{
    private const string Id = "11111111-2222-3333-4444-555555555555";
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 11, 0, 0, TimeSpan.Zero);

    private static SessionEvent Ev(EventPayload payload, DateTimeOffset? at) => new(Id, null, at, "screen", payload);

    private static Session Working()
    {
        var session = new Session(Id);
        session.Apply(Ev(new SessionStarted(AgentKind.Codex, "/Users/example/skills", "main"), T0));
        session.Apply(Ev(new ToolCallStarted("c1", "exec", "github create_pull_request"), T0.AddSeconds(1)));
        return session;
    }

    [Fact]
    public void A_dialog_on_screen_is_a_permission_prompt_with_its_question()
    {
        var session = Working();

        session.Apply(Ev(new ScreenRead("Allow GitHub to create a pull request?", null), null));

        Assert.True(session.NeedsAttention);
        Assert.Equal(new Attention(AttentionKind.PermissionPrompt, "Allow GitHub to create a pull request?"), session.ToSnapshot().Attention);
    }

    [Fact]
    public void A_question_on_screen_is_a_question_for_Simon()
    {
        var session = Working();

        session.Apply(Ev(new ScreenRead("Which colour do you prefer?", null, AttentionKind.QuestionToSimon), null));

        Assert.True(session.NeedsAttention);
        Assert.Equal(new Attention(AttentionKind.QuestionToSimon, "Which colour do you prefer?"), session.ToSnapshot().Attention);
    }

    [Theory]
    [InlineData(AttentionKind.WorkflowLaunchPrompt, "Run a dynamic workflow?")]
    [InlineData(AttentionKind.LargeWorkflowWarning, "Large workflow · /workflows to stop")]
    public void A_workflow_prompt_on_screen_keeps_its_own_kind_never_an_ordinary_permission(AttentionKind kind, string shown)
    {
        var session = Working();

        session.Apply(Ev(new ScreenRead(shown, null, kind), null));

        Assert.True(session.NeedsAttention);
        Assert.Equal(new Attention(kind, shown), session.ToSnapshot().Attention);
    }

    [Fact]
    public void Once_the_dialog_is_gone_the_session_is_as_its_log_says()
    {
        var session = Working();
        session.Apply(Ev(new ScreenRead("Allow GitHub to create a pull request?", null), null));

        session.Apply(Ev(new ScreenRead(null, null), null));

        Assert.False(session.NeedsAttention);
        Assert.Null(session.ToSnapshot().Attention);
        Assert.NotNull(session.CurrentTool); // Still running the call it asked about.
    }

    [Fact]
    public void Reading_the_screen_is_not_activity_of_the_agent()
    {
        var session = Working();

        session.Apply(Ev(new ScreenRead("Do you want to proceed?", null), null));

        Assert.Equal(T0.AddSeconds(1), session.LastActivityAt);
    }

    [Fact]
    public void What_the_log_says_the_session_waits_for_comes_first()
    {
        var session = Working();
        session.Apply(Ev(new AttentionRaised(AttentionKind.WorkflowLaunchPrompt, "Launch review workflow"), T0.AddSeconds(2)));

        session.Apply(Ev(new ScreenRead("Do you want to proceed?", null), null));

        Assert.Equal(AttentionKind.WorkflowLaunchPrompt, session.ToSnapshot().Attention?.Kind);
    }

    [Fact]
    public void Work_shown_on_screen_after_the_turn_ended_is_in_the_snapshot()
    {
        var session = Working();
        session.Apply(Ev(new AttentionRaised(AttentionKind.Finished, null), T0.AddSeconds(2)));

        session.Apply(Ev(new ScreenRead(null, "Waiting for 1 dynamic workflow to finish"), null));

        Assert.Equal("Waiting for 1 dynamic workflow to finish", session.ToSnapshot().ScreenActivity);
        Assert.False(session.NeedsAttention);
    }
}
