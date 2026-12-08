using System.Net;
using System.Text.Json;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Events;

/// <summary>
/// Issue #39: a session's details show its recent conversation. It is read for one session when its details open,
/// not sent with every session on the event stream.
/// </summary>
public sealed class SessionMessagesTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public SessionMessagesTests() => app = new TerminalsApp(factory, new FakeTerminalHost());

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task A_sessions_recent_conversation_is_read_oldest_first()
    {
        var at = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
        app.Sessions.Receive(new SessionEvent("s1", null, at, "{}", new MessageAdded(MessageRole.User, "Fix the race")));
        app.Sessions.Receive(new SessionEvent("s1", null, at.AddSeconds(5), "{}", new MessageAdded(MessageRole.Assistant, "**Done.**")));

        using var response = await GetAsync("/api/sessions/s1/messages");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            [("user", "Fix the race", at), ("assistant", "**Done.**", at.AddSeconds(5))],
            body.RootElement.EnumerateArray().Select(m => (m.GetProperty("role").GetString(), m.GetProperty("text").GetString(), m.GetProperty("at").GetDateTimeOffset())));
    }

    [Fact]
    public async Task A_session_Switchboard_does_not_show_is_not_found()
    {
        using var response = await GetAsync("/api/sessions/unknown/messages");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_conversation_needs_the_session_cookie()
    {
        app.Sessions.Receive(new SessionEvent("s1", null, null, "{}", new MessageAdded(MessageRole.User, "secret plan")));

        using var response = await GetAsync("/api/sessions/s1/messages", signIn: false);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, bool signIn = true)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }
}
