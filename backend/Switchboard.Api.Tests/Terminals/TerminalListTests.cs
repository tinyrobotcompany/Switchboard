using System.Net;
using System.Text.Json;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// SWB-061 (#44): <c>GET /api/terminals</c> lists the terminals Switchboard started, so the page can open one, with the
/// session each runs, so a session card can open its terminal (Simon's test of 2026-12-07, point 3).
/// </summary>
public sealed class TerminalListTests : IDisposable
{
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public TerminalListTests() => app = new TerminalsApp(factory, terminals);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task The_list_holds_every_terminal_Switchboard_started()
    {
        terminals.Listed.Add(new OwnedTerminal(
            FakeTerminalHost.KnownId, AgentKind.ClaudeCode, "/p/Weather Station", new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero),
            SessionId: "c1"));
        terminals.Listed.Add(new OwnedTerminal(
            "11111111-1111-1111-1111-111111111111", AgentKind.Codex, "/p/Voxa", new DateTimeOffset(2026, 12, 6, 9, 30, 0, TimeSpan.Zero)));
        // The Codex session that terminal started, as the log follower reports it a few seconds later.
        app.Sessions.Receive(new SessionEvent(
            CodexSession, null, new DateTimeOffset(2026, 12, 6, 9, 30, 4, TimeSpan.Zero), "{}", new SessionStarted(AgentKind.Codex, "/p/Voxa", "main")));
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/terminals"), secret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var listed = body.RootElement.EnumerateArray().Select(t => (
            t.GetProperty("id").GetString(), t.GetProperty("agent").GetString(), t.GetProperty("projectDirectory").GetString(),
            t.GetProperty("startedAt").GetDateTimeOffset(), t.GetProperty("sessionId").GetString(), t.EnumerateObject().Count()));
        Assert.Equal(
            [
                (FakeTerminalHost.KnownId, "claudeCode", "/p/Weather Station", new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero), "c1", 5),
                ("11111111-1111-1111-1111-111111111111", "codex", "/p/Voxa", new DateTimeOffset(2026, 12, 6, 9, 30, 0, TimeSpan.Zero), CodexSession, 5),
            ],
            listed);
        // The match is kept with the terminal, so it does not depend on the session still being read.
        Assert.Equal([("11111111-1111-1111-1111-111111111111", CodexSession)], terminals.Recorded);
    }

    [Theory]
    [InlineData("not-a-uuid", false)]
    [InlineData(CodexSession, true)]
    public async Task A_match_that_cannot_be_kept_is_still_listed_and_never_fails_the_list(string session, bool failToKeep)
    {
        terminals.Listed.Add(new OwnedTerminal("11111111-1111-1111-1111-111111111111", AgentKind.Codex, "/p/Voxa", new DateTimeOffset(2026, 12, 6, 9, 30, 0, TimeSpan.Zero)));
        app.Sessions.Receive(new SessionEvent(
            session, null, new DateTimeOffset(2026, 12, 6, 9, 30, 4, TimeSpan.Zero), "{}", new SessionStarted(AgentKind.Codex, "/p/Voxa", "main")));
        terminals.RecordFailure = failToKeep ? new TerminalHostException("tmux set-option failed") : null;
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/terminals"), secret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(session, Assert.Single(body.RootElement.EnumerateArray()).GetProperty("sessionId").GetString());
        Assert.Empty(terminals.Recorded); // Only a session id is kept, and a failure to keep it is tried again next time.
    }

    [Fact]
    public async Task A_terminal_whose_session_is_not_known_is_listed_with_a_null_session()
    {
        terminals.Listed.Add(new OwnedTerminal("11111111-1111-1111-1111-111111111111", AgentKind.Codex, "/p/Voxa", new DateTimeOffset(2026, 12, 6, 9, 30, 0, TimeSpan.Zero)));
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/terminals"), secret));

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, Assert.Single(body.RootElement.EnumerateArray()).GetProperty("sessionId").ValueKind);
    }

    private const string CodexSession = "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f";

    [Fact]
    public async Task Without_terminals_the_list_is_empty()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/terminals"), secret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_list_needs_the_session_cookie()
    {
        using var client = app.CreateLocalClient();

        using var response = await client.GetAsync("/api/terminals");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, terminals.ListRequests);
    }
}
