using System.Text.Json;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests;

/// <summary>The browser-facing JSON shape, checked against docs/contracts/session-snapshot.example.json.</summary>
public sealed class SessionContractTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    /// <summary>One sample of every payload type, in the order a real session could produce them.</summary>
    public static readonly IReadOnlyList<SessionEvent> EveryPayload =
    [
        Ev(new SessionStarted(AgentKind.ClaudeCode, "/Users/example/demo/.worktrees/backend", "feat/backend"), 0),
        Ev(new TitleChanged("Scaffold the backend"), 1),
        Ev(new ModelChanged("claude-opus-5-5"), 1),
        Ev(new MessageAdded(MessageRole.User, "Scaffold the backend."), 2),
        Ev(new SubAgentStarted("Write tests", "workflow-subagent", "claude-opus-5-5", null, "wf_1", "Build", "scaffold"), 3, "a1"),
        Ev(new SubAgentResumed(), 3, "a1"),
        Ev(new LocationChanged("/Users/example/demo/.worktrees/tests", "test/backend"), 3, "a1"),
        Ev(new ToolCallStarted("c1", "Bash", "dotnet test"), 4, "a1"),
        Ev(new ToolCallFinished("c1", Failed: false), 5, "a1"),
        Ev(new TokensUsed(new TokenUsage(100, 50, 1000, 200, 0)), 5, "a1"),
        Ev(new ReportReceived([new ReportField("AGENT", "tests"), new ReportField("Risks and readiness", "ready for AiC review")]), 6, "a1"),
        Ev(new SubAgentFinished(), 6, "a1"),
        Ev(new ToolCallStarted("c2", "Bash", "gh pr create"), 7),
        Ev(new TokensUsed(new TokenUsage(10, 20, 300, 40, 5)), 7),
        Ev(new PullRequestOpened(64, "https://github.com/example/demo/pull/64"), 8),
        Ev(new BackgroundShellStarted("b1", "npm run dev"), 8),
        Ev(new BackgroundShellFinished("b1"), 8),
        Ev(new IgnoredLine("file-history-snapshot"), 8),
        Ev(new UnrecognisedLine("unknown type new-thing"), 9),
        Ev(new AttentionRaised(AttentionKind.PermissionPrompt, "Bash: gh pr create"), 9),
        new("session-1", null, null, "screen", new ScreenRead(null, "Waiting for 1 dynamic workflow to finish")),
    ];

    private static SessionEvent Ev(EventPayload payload, int second, string? agent = null) =>
        new("session-1", agent, T0.AddSeconds(second), $"{{\"line\":\"{payload.GetType().Name}\"}}", payload);

    [Fact]
    public void Every_payload_type_has_a_contract_sample()
    {
        var types = SessionContract.PayloadTypes.Select(t => t.Name).Order();
        var sampled = EveryPayload.Select(e => e.Payload.GetType().Name).Distinct().Order();
        Assert.Equal(types, sampled);
    }

    [Fact]
    public void The_snapshot_matches_the_documented_example()
    {
        var session = new Session("session-1");
        foreach (var e in EveryPayload)
        {
            session.Apply(e);
        }

        var actual = JsonSerializer.Serialize(session.ToSnapshot(), SessionContract.JsonOptions);
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contract", "session-snapshot.example.json"));
        Assert.Equal(Normalise(expected), Normalise(actual));
    }

    [Fact]
    public void Every_event_serialises_with_its_type_name()
    {
        foreach (var e in EveryPayload)
        {
            var json = JsonSerializer.SerializeToElement(e, SessionContract.JsonOptions);
            var name = e.Payload.GetType().Name;
            Assert.Equal(char.ToLowerInvariant(name[0]) + name[1..], json.GetProperty("payload").GetProperty("type").GetString());
            Assert.Equal(e.Raw, json.GetProperty("raw").GetString());
        }
    }

    private static string Normalise(string json) =>
        JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement, new JsonSerializerOptions { WriteIndented = true });
}
