using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

/// <summary>Issue #108: every text the browser is shown from a session's logs has its secrets hidden.</summary>
public sealed class SessionSecretTests
{
    private const string Id = "session-1";
    private const string Hidden = SecretMask.Hidden;
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    // Built from pieces, so the source holds nothing the repository's secret scan would flag.
    private static readonly string Key = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9", 6));

    private static SessionEvent Ev(EventPayload payload, int second = 0, string? agent = null, string raw = "raw") =>
        new(Id, agent, T0.AddSeconds(second), raw, payload);

    private static Session WithSecrets()
    {
        var session = new Session(Id);
        session.Apply(Ev(new SessionStarted(AgentKind.ClaudeCode, "/Users/example/demo", "main")));
        session.Apply(Ev(new TitleChanged($"Rotate {Key}"), 1));
        session.Apply(Ev(new MessageAdded(MessageRole.User, $"The key is {Key}"), 2));
        session.Apply(Ev(new ToolCallStarted("t1", "Bash", $"export GITHUB_TOKEN={Key}"), 3));
        session.Apply(Ev(new AttentionRaised(AttentionKind.PermissionPrompt, $"Allow curl with {Key}?"), 4));
        session.Apply(Ev(new ReportReceived([new ReportField("Changes", $"Used {Key}")]), 5));
        session.Apply(Ev(new SubAgentStarted($"Check {Key}", "general-purpose", null, null, null, null), 6, "a1"));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, $"Found {Key}"), 7, "a1"));
        session.Apply(Ev(new UnrecognisedLine("unknown type"), 8, raw: $"{{\"token\":\"{Key}\"}}"));
        session.Apply(Ev(new BackgroundShellStarted("b1", $"export GITHUB_TOKEN={Key}"), 9));
        session.Apply(Ev(new ScreenRead(null, $"Reading {Key}"), 9));
        return session;
    }

    [Fact]
    public void The_browser_view_hides_secrets_in_every_text()
    {
        var shown = WithSecrets().ToSnapshot();

        Assert.Equal($"Rotate {Hidden}", shown.Title);
        Assert.Equal($"export GITHUB_TOKEN={Hidden}", shown.CurrentTool?.Summary);
        Assert.Equal($"Allow curl with {Hidden}?", shown.Attention?.Detail);
        Assert.Equal($"Used {Hidden}", Assert.Single(Assert.Single(shown.Reports).Fields).Value);
        var agent = Assert.Single(shown.Agents);
        Assert.Equal($"Check {Hidden}", agent.Description);
        Assert.Equal($"Found {Hidden}", agent.LastMessage?.Text);
        Assert.Equal($"{{\"token\":\"{Hidden}\"}}", Assert.Single(shown.Diagnostics.RecentUnrecognised).Raw);
        Assert.Equal($"Reading {Hidden}", shown.ScreenActivity);
        Assert.Equal($"export GITHUB_TOKEN={Hidden}", Assert.Single(shown.BackgroundShells!).Command);
    }

    [Fact]
    public void The_last_message_hides_secrets()
    {
        var session = new Session(Id);
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, $"The key is {Key}")));
        Assert.Equal($"The key is {Hidden}", session.ToSnapshot().LastMessage?.Text);
    }

    [Fact]
    public void The_shown_conversation_hides_secrets()
    {
        var message = Assert.Single(WithSecrets().ShownMessages());
        Assert.Equal(new RecentMessage(MessageRole.User, $"The key is {Hidden}", T0.AddSeconds(2)), message);
    }

    [Fact]
    public void The_session_keeps_what_it_read_so_only_what_is_shown_changes()
    {
        var session = WithSecrets();
        Assert.Equal($"The key is {Key}", Assert.Single(session.RecentMessages).Text);
    }
}
