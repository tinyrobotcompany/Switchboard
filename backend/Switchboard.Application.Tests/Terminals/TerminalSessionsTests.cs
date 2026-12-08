using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Tests.Terminals;

/// <summary>
/// Point 3 of Simon's test (2026-12-07): a session card opens the terminal that runs it. A Claude Code or resumed
/// terminal knows its session; a new Codex one is matched to the first Codex session launched in its folder after it.
/// </summary>
public sealed class TerminalSessionsTests
{
    private static readonly DateTimeOffset Nine = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    private static OwnedTerminal Codex(string id, string folder, DateTimeOffset started) => new(id, AgentKind.Codex, folder, started);

    private static KnownLaunch Launch(string id, AgentKind agent, string folder, DateTimeOffset? started) => new(id, agent, folder, started);

    [Fact]
    public void A_new_Codex_terminal_runs_the_first_Codex_session_launched_in_its_folder_after_it_started()
    {
        var terminals = TerminalSessions.Link(
            [Codex("t1", "/p/Voxa", Nine)],
            [
                Launch("before", AgentKind.Codex, "/p/Voxa", Nine.AddMinutes(-5)),
                Launch("elsewhere", AgentKind.Codex, "/p/Weather", Nine.AddSeconds(2)),
                Launch("claude", AgentKind.ClaudeCode, "/p/Voxa", Nine.AddSeconds(1)),
                Launch("later", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(9)),
                Launch("first", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(3)),
            ]);

        Assert.Equal("first", Assert.Single(terminals).SessionId);
    }

    [Fact]
    public void Two_Codex_terminals_in_one_folder_each_get_their_own_session_in_start_order()
    {
        var terminals = TerminalSessions.Link(
            [Codex("t2", "/p/Voxa", Nine.AddMinutes(1)), Codex("t1", "/p/Voxa", Nine)],
            [Launch("b", AgentKind.Codex, "/p/Voxa", Nine.AddMinutes(1).AddSeconds(2)), Launch("a", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(2))]);

        Assert.Equal([("t2", "b"), ("t1", "a")], terminals.Select(t => (t.Id, t.SessionId)));
    }

    [Fact]
    public void An_earlier_terminal_never_takes_the_session_of_a_later_one_in_the_same_folder()
    {
        // Only the later terminal's session has appeared yet: the earlier one waits for its own.
        var terminals = TerminalSessions.Link(
            [Codex("t1", "/p/Voxa", Nine), Codex("t2", "/p/Voxa", Nine.AddMinutes(1))],
            [Launch("b", AgentKind.Codex, "/p/Voxa", Nine.AddMinutes(1).AddSeconds(2))]);

        Assert.Equal([("t1", (string?)null), ("t2", "b")], terminals.Select(t => (t.Id, t.SessionId)));
    }

    [Fact]
    public void A_session_within_the_start_tolerance_of_the_next_terminal_is_that_terminals()
    {
        // tmux rounds the later start down to the second, so its session may look up to two seconds early.
        var terminals = TerminalSessions.Link(
            [Codex("t1", "/p/Voxa", Nine), Codex("t2", "/p/Voxa", Nine.AddMinutes(1))],
            [Launch("b", AgentKind.Codex, "/p/Voxa", Nine.AddMinutes(1).AddSeconds(-1))]);

        Assert.Equal([("t1", (string?)null), ("t2", "b")], terminals.Select(t => (t.Id, t.SessionId)));
    }

    [Fact]
    public void Two_terminals_started_in_the_same_folder_within_two_seconds_stay_unknown()
    {
        var terminals = TerminalSessions.Link(
            [Codex("t1", "/p/Voxa", Nine), Codex("t2", "/p/Voxa", Nine.AddSeconds(2))],
            [Launch("a", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(1)), Launch("b", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(2))]);

        Assert.All(terminals, t => Assert.Null(t.SessionId)); // tmux cannot tell which started first.
    }

    [Fact]
    public void A_session_another_terminal_already_runs_is_not_given_again()
    {
        var resumed = new OwnedTerminal("t0", AgentKind.Codex, "/p/Voxa", Nine, SessionId: "a");

        var terminals = TerminalSessions.Link(
            [resumed, Codex("t1", "/p/Voxa", Nine)],
            [Launch("a", AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(1))]);

        Assert.Equal([("t0", "a"), ("t1", (string?)null)], terminals.Select(t => (t.Id, t.SessionId)));
    }

    [Fact]
    public void A_terminal_whose_session_is_known_keeps_it_and_one_without_a_match_stays_unknown()
    {
        var claude = new OwnedTerminal("t0", AgentKind.ClaudeCode, "/p/Voxa", Nine, SessionId: "c");

        var terminals = TerminalSessions.Link([claude, Codex("t1", "/p/Voxa", Nine)], [Launch("x", AgentKind.Codex, "/p/Voxa", null)]);

        Assert.Equal([("t0", "c"), ("t1", (string?)null)], terminals.Select(t => (t.Id, t.SessionId)));
    }

    [Fact]
    public async Task A_match_that_could_not_be_kept_is_reported_so_it_can_be_logged()
    {
        const string session = "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f";
        var host = new FailingHost(Codex("t1", "/p/Voxa", Nine));
        var reported = new List<(string Terminal, string Session, string Reason)>();

        var terminals = await TerminalSessions.ListAsync(
            host, [Launch(session, AgentKind.Codex, "/p/Voxa", Nine.AddSeconds(1))], CancellationToken.None,
            (terminal, sessionId, error) => reported.Add((terminal.Id, sessionId, error.Message)));

        Assert.Equal(session, Assert.Single(terminals).SessionId); // Still listed with its match.
        Assert.Equal([("t1", session, "tmux set-option failed")], reported);
    }

    /// <summary>Lists one terminal and fails to keep any session for it.</summary>
    private sealed class FailingHost(OwnedTerminal terminal) : ITerminalHost
    {
        public Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OwnedTerminal>>([terminal]);

        public Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken) =>
            throw new TerminalHostException("tmux set-option failed");

        public Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> StopAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
