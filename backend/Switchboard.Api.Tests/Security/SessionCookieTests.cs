using System.Net;
using System.Text;

namespace Switchboard.Api.Tests.Security;

/// <summary>ADR-0004 §3: exchanging the start-up token for the session cookie, and the cookie check on data requests.</summary>
public sealed class SessionCookieTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task The_right_token_gives_204_and_a_strict_secure_http_only_cookie_scoped_to_the_api()
    {
        using var client = factory.CreateLocalClient();

        using var response = await SwitchboardFactory.PostSessionAsync(client, factory.ReadToken());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var parts = setCookie.Split(';', StringSplitOptions.TrimEntries);
        var attributes = parts[1..].Select(part => part.ToLowerInvariant()).Order().ToArray();
        Assert.Equal(["httponly", "path=/api", "samesite=strict", "secure"], attributes);
        var value = parts[0][(SwitchboardFactory.CookieName.Length + 1)..];
        Assert.Matches("^[A-Za-z0-9_-]{43}$", value);
    }

    [Fact]
    public async Task The_cookie_holds_a_session_secret_that_is_not_the_token()
    {
        using var client = factory.CreateLocalClient();

        var secret = await factory.SignInAsync(client);

        Assert.NotEqual(factory.ReadToken(), secret);
    }

    [Fact]
    public async Task Every_sign_in_of_one_start_gets_the_same_session_secret()
    {
        using var client = factory.CreateLocalClient();

        Assert.Equal(await factory.SignInAsync(client), await factory.SignInAsync(client));
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    public async Task A_wrong_token_gives_401_and_no_cookie(string token)
    {
        using var client = factory.CreateLocalClient();
        _ = factory.ReadToken();

        using var response = await SwitchboardFactory.PostSessionAsync(client, token);

        AssertUnauthorisedWithoutCookie(response);
    }

    [Fact]
    public async Task A_token_with_one_character_changed_gives_401()
    {
        using var client = factory.CreateLocalClient();
        var token = factory.ReadToken();
        var altered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        using var response = await SwitchboardFactory.PostSessionAsync(client, altered);

        AssertUnauthorisedWithoutCookie(response);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[\"token\"]")]
    [InlineData("{\"token\":42}")]
    [InlineData("{\"token\":null}")]
    public async Task A_missing_token_gives_401_and_no_cookie(string body)
    {
        using var client = factory.CreateLocalClient();
        _ = factory.ReadToken();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/session")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        AssertUnauthorisedWithoutCookie(response);
    }

    [Fact]
    public async Task An_oversized_body_gives_401_even_with_the_token()
    {
        using var client = factory.CreateLocalClient();
        var body = $"{{\"padding\":\"{new string('x', 8192)}\",\"token\":\"{factory.ReadToken()}\"}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/session")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        AssertUnauthorisedWithoutCookie(response);
    }

    [Fact]
    public async Task A_token_from_a_previous_start_gives_401()
    {
        string staleToken;
        using (var previous = new SwitchboardFactory(factory.StateDirectory))
        {
            staleToken = previous.ReadToken();
        }

        using var client = factory.CreateLocalClient();
        Assert.NotEqual(staleToken, factory.ReadToken());

        using var response = await SwitchboardFactory.PostSessionAsync(client, staleToken);

        AssertUnauthorisedWithoutCookie(response);
    }

    [Fact]
    public async Task A_data_request_without_the_cookie_gives_401()
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync("/api/sessions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    public async Task A_data_request_with_a_wrong_cookie_gives_401(string cookie)
    {
        using var client = factory.CreateLocalClient();
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), cookie);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_data_request_with_the_token_as_cookie_gives_401()
    {
        using var client = factory.CreateLocalClient();
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), factory.ReadToken());

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_cookie_from_a_previous_start_gives_401()
    {
        string staleSecret;
        using (var previous = new SwitchboardFactory(factory.StateDirectory))
        using (var previousClient = previous.CreateLocalClient())
        {
            staleSecret = await previous.SignInAsync(previousClient);
        }

        using var client = factory.CreateLocalClient();
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), staleSecret);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_data_request_with_the_cookie_passes_the_checks()
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), secret);

        using var response = await client.SendAsync(request);

        // No data endpoint exists yet, so passing every check ends at routing.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_state_changing_data_request_needs_the_cookie_too()
    {
        using var client = factory.CreateLocalClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sessions/s1/input");
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/API/sessions")]
    [InlineData("/api/session")]
    [InlineData("/api/health/extra")]
    [InlineData("/API/health")]
    public async Task Only_the_exact_open_endpoints_skip_the_cookie(string path)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_token_exchange_is_open_only_at_its_exact_lower_case_path()
    {
        using var client = factory.CreateLocalClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/API/session")
        {
            Content = new StringContent($"{{\"token\":\"{factory.ReadToken()}\"}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/apix")]
    public async Task Paths_outside_the_api_need_no_cookie(string path)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        // The static UI is served later (#36); today these paths simply do not exist.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static void AssertUnauthorisedWithoutCookie(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task The_page_can_check_that_its_cookie_was_kept()
    {
        // A browser that drops the Secure cookie on http://127.0.0.1 (Safari) signs in but then has no session: the
        // page asks here right after signing in, so it can say so instead of failing every request (Simon, 2026-12-09).
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);

        using var kept = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/session"), secret));
        using var dropped = await client.GetAsync(new Uri("/api/session", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        Assert.True(kept.Headers.CacheControl?.NoStore); // A cached 204 must never stand in for a real check.
        Assert.Equal(HttpStatusCode.Unauthorized, dropped.StatusCode);
    }
}
