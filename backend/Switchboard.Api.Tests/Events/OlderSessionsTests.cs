using System.Net;
using System.Text.Json;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Sessions;

namespace Switchboard.Api.Tests.Events;

/// <summary>
/// Issue #72: sessions older than the start-up window load when Simon asks, a page at a time, newest first. Each
/// loaded session then arrives over the event stream like any other.
/// </summary>
public sealed class OlderSessionsTests : IDisposable
{
    private readonly FakeOlderSessions older = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public OlderSessionsTests() => app = new TerminalsApp(factory, new FakeTerminalHost(), older);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task The_page_learns_how_many_older_sessions_there_are()
    {
        older.RemainingCount = 37;

        using var response = await SendAsync(HttpMethod.Get);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"remaining":37}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Asking_loads_one_page_of_twenty_and_says_what_is_left()
    {
        older.RemainingCount = 37;

        using var response = await SendAsync(HttpMethod.Post);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([20], older.Requested);
        Assert.True(older.Tokens.Single().CanBeCanceled); // A page still waiting stops if the browser goes away.
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((20, 17), (body.RootElement.GetProperty("loaded").GetInt32(), body.RootElement.GetProperty("remaining").GetInt32()));
    }

    [Fact]
    public async Task The_count_needs_the_session_cookie()
    {
        older.RemainingCount = 37;

        using var response = await SendAsync(HttpMethod.Get, signIn: false);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Loading_needs_the_session_cookie_and_Switchboards_own_origin()
    {
        using var unsigned = await SendAsync(HttpMethod.Post, signIn: false);
        using var foreign = await SendAsync(HttpMethod.Post, origin: "http://evil.example");
        using var originless = await SendAsync(HttpMethod.Post, origin: "");

        Assert.NotEqual(HttpStatusCode.OK, unsigned.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, foreign.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, originless.StatusCode);
        Assert.Empty(older.Requested);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, bool signIn = true, string? origin = null)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(method, "/api/sessions/older");
        if (origin != "")
        {
            request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin); // "" sends none.
        }
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }

    private sealed class FakeOlderSessions : IOlderSessions
    {
        public int RemainingCount { get; set; }

        public List<int> Requested { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public int Remaining => RemainingCount;

        public Task<OlderSessionsPage> LoadAsync(int count, CancellationToken cancellationToken)
        {
            Requested.Add(count);
            Tokens.Add(cancellationToken);
            var loaded = Math.Min(count, RemainingCount);
            RemainingCount -= loaded;
            return Task.FromResult(new OlderSessionsPage(loaded, RemainingCount));
        }
    }
}
