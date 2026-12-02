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
}
