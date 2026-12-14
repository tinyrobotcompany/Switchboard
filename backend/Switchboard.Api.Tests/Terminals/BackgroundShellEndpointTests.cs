using System.Net;
using System.Text;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Terminals;

public sealed class BackgroundShellEndpointTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();
    private readonly FakeTerminalHost host = new();
    private readonly TerminalsApp app;
    private static string Path(string shell = "b1") => $"/api/terminals/{FakeTerminalHost.KnownId}/shells/{shell}/stop";

    public BackgroundShellEndpointTests()
    {
        app = new(factory, new ScreenHost(host));
        host.Listed.Add(new(FakeTerminalHost.KnownId, AgentKind.ClaudeCode, "/demo", DateTimeOffset.UnixEpoch, "s1"));
        app.Sessions.Receive(new("s1", null, null, "", new SessionStarted(AgentKind.ClaudeCode, "/demo", "main")));
        app.Sessions.Receive(new("s1", null, null, "", new BackgroundShellStarted("b1", "sleep 600")));
        app.Sessions.Receive(new("s1", null, null, "", new AttentionRaised(AttentionKind.Finished, null)));
    }

    [Fact]
    public async Task A_signed_in_request_stops_only_the_selected_shell()
    {
        using var client = app.CreateLocalClient();
        var cookie = await app.SignInAsync(client);
        using var response = await client.SendAsync(Request(Path(), cookie));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(["/tasks b1\r", "x"], host.Terminal.Typed.Select(b => Encoding.UTF8.GetString(b)));
        Assert.Empty(host.Stops);
    }

    [Fact]
    public async Task An_unknown_shell_returns_a_visible_conflict_without_typing()
    {
        using var client = app.CreateLocalClient();
        var cookie = await app.SignInAsync(client);
        using var response = await client.SendAsync(Request(Path("missing"), cookie));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("no longer listed", await response.Content.ReadAsStringAsync());
        Assert.Empty(host.Terminal.Typed);
    }

    [Fact]
    public async Task An_unsigned_request_never_reaches_the_terminal()
    {
        using var client = app.CreateLocalClient();
        using var response = await client.PostAsync(Path(), null);
        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(host.Terminal.Typed);
    }

    private static HttpRequestMessage Request(string path, string cookie)
    {
        var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Post, path), cookie);
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return request;
    }

    private sealed class ScreenHost(FakeTerminalHost inner) : ITerminalHost, ITerminalScreens
    {
        public Task<string?> ScreenAsync(string id, CancellationToken ct) => Task.FromResult<string?>(inner.Terminal.Typed.Count == 0
            ? "────\n❯\n────"
            : "▔▔▔▔\n  sleep 600\n  shell\n  Status:   running\n  Command:  sleep 600\n\n  Output\n  No output yet\n  ← to go back · x to stop · enter/space to close · esc to close");
        public Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);
        public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken ct) => inner.AttachAsync(id, ct);
        public Task<OwnedTerminal> StartAsync(TerminalStart s, CancellationToken ct) => inner.StartAsync(s, ct);
        public Task<bool> StopAsync(string id, CancellationToken ct) => inner.StopAsync(id, ct);
        public Task<bool> RecordSessionAsync(string id, string session, CancellationToken ct) => inner.RecordSessionAsync(id, session, ct);
    }

    public void Dispose() { app.Dispose(); factory.Dispose(); }
}
