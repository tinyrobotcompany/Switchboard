using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

/// <summary>Issue #33 (PRD OBS-05): an agent's return-format report becomes one of its session's reports.</summary>
public sealed class SessionReportTests
{
    private const string Id = "session-1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private const string Report = "AGENT: tests\nChanges: the parser\nRisks and readiness: ready for AiC review";

    private static SessionEvent Ev(EventPayload payload, int second = 0, string? agent = null) =>
        new(Id, agent, T0.AddSeconds(second), "raw", payload);

    [Fact]
    public void A_report_an_agent_writes_is_kept_with_its_agent_and_time()
    {
        var session = new Session(Id);
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, $"Done.\n\n{Report}"), 5, "a1"));

        var report = Assert.Single(session.Reports);
        Assert.Equal("a1", report.AgentId);
        Assert.Equal(T0.AddSeconds(5), report.Timestamp);
        Assert.Equal(["AGENT", "Changes", "Risks and readiness"], report.Fields.Select(field => field.Name));
    }

    [Fact]
    public void A_report_quoted_again_is_kept_once()
    {
        var session = new Session(Id);
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, Report), 5, "a1"));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, $"The agent reported:\n\n{Report}"), 9)); // The AiC shows it.

        Assert.Equal("a1", Assert.Single(session.Reports).AgentId);
    }

    [Fact]
    public void A_report_the_AiC_quoted_before_its_agent_was_read_is_the_agents()
    {
        var session = new Session(Id);
        // The main log is read before the sub-agents' logs, so the AiC's copy comes first.
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, Report), 9));
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, Report), 5, "a1"));

        Assert.Equal("a1", Assert.Single(session.Reports).AgentId);
    }

    [Fact]
    public void A_report_in_what_Simon_writes_is_not_an_agent_report()
    {
        var session = new Session(Id);
        session.Apply(Ev(new MessageAdded(MessageRole.User, Report)));
        Assert.Empty(session.Reports);
    }

    [Fact]
    public void A_report_missing_fields_is_shown_as_partial()
    {
        var session = new Session(Id);
        session.Apply(Ev(new MessageAdded(MessageRole.Assistant, Report)));
        session.Apply(Ev(new ReportReceived([.. ReturnFormat.FieldNames.Select(name => new ReportField(name, "x"))])));

        Assert.Equal([true, false], session.ToSnapshot().Reports.Select(report => report.Partial));
    }
}
