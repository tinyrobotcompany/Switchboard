using System.Net;
using System.Security.Cryptography;

namespace Switchboard.Api.Tests.Security;

/// <summary>ADR-0004 §4: the Host check on every request and the Origin check on state changes and WebSocket upgrades.</summary>
public sealed class HostAndOriginCheckTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task Health_answers_on_both_allowed_hosts(string host)
    {
        using var client = factory.CreateLocalClient(host);

        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("LOCALHOST:4821")]
    [InlineData("LocalHost:4821")]
    public async Task The_host_name_is_matched_without_regard_to_letter_case(string host)
    {
        using var client = factory.CreateLocalClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Host = host; // Sent as written; a URI would lowercase it.

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("HTTP://127.0.0.1:4821")]
    [InlineData("http://LOCALHOST:4821")]
    [InlineData("Http://LocalHost:4821")]
    public async Task The_origin_is_matched_without_regard_to_letter_case(string origin)
    {
        using var client = factory.CreateLocalClient();
        using var request = SessionRequest("/api/session", factory.ReadToken());
        request.Headers.Add("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1:4820/api/health")]
    [InlineData("http://localhost:4820/api/health")]
    [InlineData("http://127.0.0.1/api/health")]
    [InlineData("http://[::1]:4821/api/health")]
    [InlineData("http://127.0.0.2:4821/api/health")]
    public async Task A_wrong_host_is_forbidden(string url)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("http://attacker.example:4821/api/health")]
    [InlineData("http://attacker.example:4821/")]
    [InlineData("http://attacker.example:4821/api/sessions")]
    public async Task A_dns_rebinding_host_is_forbidden_before_any_other_check(string url)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_dns_rebinding_host_cannot_exchange_the_token()
    {
        using var client = factory.CreateLocalClient();
        using var request = SessionRequest("http://attacker.example:4821/api/session", factory.ReadToken());
        request.Headers.Add("Origin", "http://attacker.example:4821");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_post_without_origin_is_forbidden()
    {
        using var client = factory.CreateLocalClient();
        using var request = SessionRequest("/api/session", factory.ReadToken());

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("http://attacker.example")]
    [InlineData("http://attacker.example:4821")]
    [InlineData("http://127.0.0.1:4820")]
    [InlineData("https://127.0.0.1:4821")]
    [InlineData("http://127.0.0.1:4821/")]
    [InlineData("null")]
    public async Task A_post_from_a_foreign_origin_is_forbidden(string origin)
    {
        using var client = factory.CreateLocalClient();

        using var response = await SwitchboardFactory.PostSessionAsync(client, factory.ReadToken(), origin);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task Every_state_changing_method_needs_the_origin(string method)
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(new HttpMethod(method), "/api/sessions"), secret);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1:4821")]
    [InlineData("http://localhost:4821")]
    public async Task A_post_from_either_local_origin_is_accepted(string origin)
    {
        using var client = factory.CreateLocalClient();

        using var response = await SwitchboardFactory.PostSessionAsync(client, factory.ReadToken(), origin);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("http://attacker.example")]
    [InlineData(null)]
    public async Task A_websocket_upgrade_from_a_foreign_or_missing_origin_is_forbidden(string? origin)
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        using var request = WebSocketUpgrade(secret, origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_websocket_upgrade_from_the_local_origin_with_the_cookie_passes_the_checks()
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        using var request = WebSocketUpgrade(secret, SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        // No terminal endpoint exists yet (SWB-061), so passing every check ends at routing.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_get_does_not_need_an_origin()
    {
        using var client = factory.CreateLocalClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Add("Origin", "http://attacker.example");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage SessionRequest(string url, string token) =>
        new(HttpMethod.Post, url)
        {
            Content = new StringContent($"{{\"token\":\"{token}\"}}", System.Text.Encoding.UTF8, "application/json"),
        };

    private static HttpRequestMessage WebSocketUpgrade(string sessionSecret, string? origin)
    {
        var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/terminal"), sessionSecret);
        request.Headers.Add("Connection", "Upgrade");
        request.Headers.Add("Upgrade", "websocket");
        request.Headers.Add("Sec-WebSocket-Version", "13");
        // A fresh random nonce, as a browser sends (RFC 6455 §4.1).
        request.Headers.Add("Sec-WebSocket-Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }
}
