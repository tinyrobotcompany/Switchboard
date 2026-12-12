using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

public sealed class SessionEventTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void An_event_needs_a_session_id(string id) =>
        Assert.Throws<ArgumentException>(() => new SessionEvent(id, null, null, "{}", new TitleChanged("x")));

    [Fact]
    public void An_event_keeps_its_raw_line_and_payload()
    {
        var payload = new TitleChanged("x");
        var e = new SessionEvent("s", "a", null, "{\"raw\":1}", payload);
        Assert.Equal("{\"raw\":1}", e.Raw);
        Assert.Same(payload, e.Payload);
        Assert.Equal("a", e.AgentId);
    }

    [Fact]
    public void An_event_needs_a_payload_and_a_raw_line()
    {
        Assert.Throws<ArgumentNullException>(() => new SessionEvent("s", null, null, "{}", null!));
        Assert.Throws<ArgumentNullException>(() => new SessionEvent("s", null, null, null!, new TitleChanged("x")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_sub_agent_id_cannot_be_blank(string agentId)
    {
        Assert.Throws<ArgumentException>(() => new SessionEvent("s", agentId, null, "{}", new SubAgentStarted("d", null, null, null, null, null)));
        Assert.Throws<ArgumentException>(() => new SessionEvent("s", agentId, null, "{}", new SubAgentFinished()));
        Assert.Throws<ArgumentException>(() => new SessionEvent("s", agentId, null, "{}", new MessageAdded(MessageRole.Assistant, "x")));
    }

    [Fact]
    public void A_sub_agent_start_needs_the_sub_agent_id() =>
        Assert.Throws<ArgumentException>(() => new SessionEvent("s", null, null, "{}", new SubAgentStarted("d", null, null, null, null, null)));

    [Fact]
    public void A_sub_agent_end_needs_the_sub_agent_id() =>
        Assert.Throws<ArgumentException>(() => new SessionEvent("s", null, null, "{}", new SubAgentFinished()));

    [Fact]
    public void Token_counts_cannot_be_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TokenUsage(-1, 0, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TokenUsage(0, 0, 0, 0, -1));
    }

    public static TheoryData<string, Func<object>> InvalidPayloads => new()
    {
        { "blank working directory", () => new SessionStarted(AgentKind.Codex, " ", null) },
        { "unknown agent kind", () => new SessionStarted((AgentKind)99, "/x", null) },
        { "null working directory", () => new LocationChanged(null!, null) },
        { "blank model", () => new ModelChanged("") },
        { "blank title", () => new TitleChanged(" ") },
        { "null message", () => new MessageAdded(MessageRole.User, null!) },
        { "unknown role", () => new MessageAdded((MessageRole)9, "x") },
        { "blank tool call id", () => new ToolCallStarted("", "Bash", "x") },
        { "blank tool name", () => new ToolCallStarted("c", " ", "x") },
        { "null tool summary", () => new ToolCallStarted("c", "Bash", null!) },
        { "blank finished call id", () => new ToolCallFinished("", false) },
        { "null token usage", () => new TokensUsed(null!) },
        { "null sub-agent description", () => new SubAgentStarted(null!, null, null, null, null, null) },
        { "unknown attention", () => new AttentionRaised((AttentionKind)42, null) },
        { "blank sub-agent type", () => new SubAgentStarted("d", " ", null, null, null, null) },
        { "blank sub-agent model", () => new SubAgentStarted("d", null, "", null, null, null) },
        { "blank parent agent id", () => new SubAgentStarted("d", null, null, " ", null, null) },
        { "blank workflow run id", () => new SubAgentStarted("d", null, null, null, "", null) },
        { "blank workflow name", () => new SubAgentStarted("d", null, null, null, null, null, " ") },
        { "blank workflow phase", () => new SubAgentStarted("d", null, null, null, null, " ") },
        { "blank start branch", () => new SessionStarted(AgentKind.Codex, "/x", " ") },
        { "blank changed branch", () => new LocationChanged("/x", "") },
        { "null report fields", () => new ReportReceived(null!) },
        { "null report field", () => new ReportReceived([null!]) },
        { "blank report field name", () => new ReportField(" ", "x") },
        { "null report field value", () => new ReportField("AGENT", null!) },
        { "PR number zero", () => new PullRequestOpened(0, "https://github.com/o/r/pull/1") },
        { "blank PR url", () => new PullRequestOpened(1, "") },
        { "blank ignored type", () => new IgnoredLine("") },
        { "blank unrecognised reason", () => new UnrecognisedLine(" ") },
    };

    [Theory]
    [MemberData(nameof(InvalidPayloads))]
    public void Payloads_refuse_missing_or_invalid_values(string because, Func<object> create)
    {
        var error = Record.Exception(create);
        Assert.True(error is ArgumentException, because);
    }

    [Fact]
    public void Empty_text_is_allowed_where_logs_produce_it()
    {
        Assert.Equal("", new MessageAdded(MessageRole.Assistant, "").Text);
        Assert.Equal("", new ToolCallStarted("c", "Bash", "").Summary);
        Assert.Equal("", new SubAgentStarted("", null, null, null, null, null).Description);
        Assert.Equal("", new ReportField("Changes", "").Value);
    }
}
