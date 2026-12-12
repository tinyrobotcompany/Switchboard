using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Tests.Terminals;

/// <summary>Each agent Switchboard runs is checked for an approval on its screen (ADR-0008).</summary>
public sealed class ScreenApprovalsTests
{
    private const string Terminal = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string Session = "11111111-2222-3333-4444-555555555555";
    private const string Dialog = "Allow GitHub to create a pull request?\n\n› 1. Allow\n  2. Cancel\nenter to submit | esc to cancel";

    private readonly Screens screens = new();
    private readonly Sink sink = new();
    private readonly OwnedTerminal owned = new(Terminal, AgentKind.Codex, "/Users/example/skills", DateTimeOffset.UnixEpoch, Session);

    private ScreenApprovals Approvals(params OwnedTerminal[] terminals) => new(new Lister(terminals), screens, sink);

    [Fact]
    public async Task An_approval_that_appears_is_reported_once_and_cleared_when_it_goes()
    {
        var approvals = Approvals(owned);
        screens.Shown[Terminal] = Dialog;

        await approvals.CheckAsync(CancellationToken.None);
        await approvals.CheckAsync(CancellationToken.None); // Still shown: nothing new.
        screens.Shown[Terminal] = "› 1. Allow chosen\n• Calling codex_apps.github.create_pull_request";
        await approvals.CheckAsync(CancellationToken.None);

        Assert.Equal(new List<string?> { "Allow GitHub to create a pull request?", null }, sink.Prompts(Session));
    }

    [Fact]
    public async Task A_terminal_whose_session_is_not_known_yet_is_not_read()
    {
        screens.Shown[Terminal] = Dialog;

        await Approvals(owned with { SessionId = null }).CheckAsync(CancellationToken.None);

        Assert.Empty(screens.Read);
        Assert.Empty(sink.Received);
    }

    [Fact]
    public async Task An_agent_that_ended_while_asking_is_no_longer_waiting()
    {
        var lister = new Lister([owned]);
        var approvals = new ScreenApprovals(lister, screens, sink);
        screens.Shown[Terminal] = Dialog;
        await approvals.CheckAsync(CancellationToken.None);

        lister.Terminals = [];
        await approvals.CheckAsync(CancellationToken.None);

        Assert.Equal(new List<string?> { "Allow GitHub to create a pull request?", null }, sink.Prompts(Session));
    }

    [Fact]
    public async Task A_screen_that_cannot_be_read_now_changes_nothing()
    {
        var approvals = Approvals(owned);
        screens.Shown[Terminal] = Dialog;
        await approvals.CheckAsync(CancellationToken.None);

        screens.Shown.Remove(Terminal); // Gone between the list and the read.
        await approvals.CheckAsync(CancellationToken.None);

        Assert.Equal(new List<string?> { "Allow GitHub to create a pull request?" }, sink.Prompts(Session));
    }

    [Fact]
    public async Task Work_shown_on_screen_is_reported_when_it_starts_and_ends()
    {
        var approvals = Approvals(owned);
        screens.Shown[Terminal] = "✻ Waiting for 1 dynamic workflow to finish\n────\n❯\n────";
        await approvals.CheckAsync(CancellationToken.None);
        await approvals.CheckAsync(CancellationToken.None);

        screens.Shown[Terminal] = "● Done.\n────\n❯\n────";
        await approvals.CheckAsync(CancellationToken.None);

        Assert.Equal(new List<string?> { "Waiting for 1 dynamic workflow to finish", null }, sink.Activities(Session));
    }

    private sealed class Screens : ITerminalScreens
    {
        public Dictionary<string, string> Shown { get; } = [];
        public List<string> Read { get; } = [];

        public Task<string?> ScreenAsync(string id, CancellationToken cancellationToken)
        {
            Read.Add(id);
            return Task.FromResult(Shown.GetValueOrDefault(id));
        }
    }

    private sealed class Lister(IReadOnlyList<OwnedTerminal> terminals) : ITerminalHost
    {
        public IReadOnlyList<OwnedTerminal> Terminals { get; set; } = terminals;

        public Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(Terminals);

        public Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> StopAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Sink : ISessionEventSink
    {
        public List<SessionEvent> Received { get; } = [];

        public void Receive(SessionEvent sessionEvent) => Received.Add(sessionEvent);

        public void Replace(string sessionId) => throw new NotSupportedException();

        public void ReplaceAgent(string sessionId, string agentId) => throw new NotSupportedException();

        public List<string?> Prompts(string session) =>
            [.. Received.Where(e => e.SessionId == session).Select(e => ((ScreenRead)e.Payload).Question)];

        public List<string?> Activities(string session) =>
            [.. Received.Where(e => e.SessionId == session).Select(e => ((ScreenRead)e.Payload).Activity)];
    }
}
