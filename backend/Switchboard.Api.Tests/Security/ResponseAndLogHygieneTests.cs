using System.Net;

namespace Switchboard.Api.Tests.Security;

/// <summary>ADR-0004 §2 and §5: no CORS headers on any response, and neither secret in any log output.</summary>
public sealed class ResponseAndLogHygieneTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task No_response_carries_an_access_control_header()
    {
        using var client = factory.CreateLocalClient();
        var responses = new List<HttpResponseMessage>();
        try
        {
            foreach (var request in RequestsCoveringEveryOutcome(factory.ReadToken()))
            {
                responses.Add(await client.SendAsync(request));
            }

            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.NoContent);
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Forbidden);
            foreach (var response in responses)
            {
                var names = response.Headers.Select(h => h.Key).Concat(response.Content.Headers.Select(h => h.Key));
                Assert.DoesNotContain(names, name => name.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            responses.ForEach(r => r.Dispose());
        }
    }

    [Fact]
    public async Task Neither_the_token_nor_the_session_secret_appears_in_any_log_output()
    {
        using var client = factory.CreateLocalClient();
        var token = factory.ReadToken();
        foreach (var request in RequestsCoveringEveryOutcome(token))
        {
            using var response = await client.SendAsync(request);
        }

        var secret = await factory.SignInAsync(client);
        using (var withCookie = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), secret))
        using (await client.SendAsync(withCookie))
        {
        }

        using (var tokenAsCookie = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions"), token))
        using (await client.SendAsync(tokenAsCookie))
        {
        }

        var entries = factory.Logs.Entries;
        Assert.NotEmpty(entries);
        Assert.DoesNotContain(entries, entry => entry.Contains(token, StringComparison.Ordinal));
        Assert.DoesNotContain(entries, entry => entry.Contains(secret, StringComparison.Ordinal));
    }

    private static IEnumerable<HttpRequestMessage> RequestsCoveringEveryOutcome(string token)
    {
        yield return new HttpRequestMessage(HttpMethod.Get, "/api/health");
        yield return SessionPost(token, SwitchboardFactory.LocalOrigin);
        yield return SessionPost("wrong", SwitchboardFactory.LocalOrigin);
        yield return SessionPost(token, "http://attacker.example");
        yield return new HttpRequestMessage(HttpMethod.Get, "/api/sessions");
        yield return new HttpRequestMessage(HttpMethod.Get, "http://attacker.example:4821/api/health");

        var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/session");
        preflight.Headers.Add("Origin", "http://attacker.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type");
        yield return preflight;
    }

    private static HttpRequestMessage SessionPost(string token, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/session")
        {
            Content = new StringContent($"{{\"token\":\"{token}\"}}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", origin);
        return request;
    }
}
