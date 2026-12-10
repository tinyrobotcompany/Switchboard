using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// ADR-0008: while Switchboard runs, an approval on the screen of an agent it runs makes that agent's session wait for
/// Simon (Simon, 2026-12-10: Codex asked "Allow GitHub to create a pull request?" and the sidebar did not say so).
/// </summary>
public sealed class ScreenApprovalServiceTests : IDisposable
{
    private const string Session = "11111111-2222-3333-4444-555555555555";
    private readonly ScreenHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public ScreenApprovalServiceTests() => app = new TerminalsApp(factory, terminals);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task An_approval_on_an_agents_screen_soon_needs_Simon_and_stops_when_answered()
    {
        app.Sessions.Receive(new SessionEvent(Session, null, DateTimeOffset.UtcNow, "{}", new SessionStarted(AgentKind.Codex, "/p/skills", "main")));
        terminals.Screen = "Allow GitHub to create a pull request?\n\n› 1. Allow\n  2. Cancel\nenter to submit | esc to cancel";
        _ = app.Server; // Starts the host and its background checks.

        await Until(() => app.Sessions.Snapshot().Single().NeedsAttention);
        Assert.Equal(new Attention(AttentionKind.PermissionPrompt, "Allow GitHub to create a pull request?"), app.Sessions.Snapshot().Single().Attention);

        terminals.Screen = "• Called codex_apps.github.create_pull_request";
        await Until(() => !app.Sessions.Snapshot().Single().NeedsAttention);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Not within 5 seconds.");
            await Task.Delay(20);
        }
    }

    private sealed class ScreenHost : ITerminalHost, ITerminalScreens
    {
        public volatile string Screen = "";

        public Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OwnedTerminal>>([new(FakeTerminalHost.KnownId, AgentKind.Codex, "/p/skills", DateTimeOffset.UnixEpoch, Session)]);

        public Task<string?> ScreenAsync(string id, CancellationToken cancellationToken) => Task.FromResult<string?>(Screen);

        public Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> StopAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
