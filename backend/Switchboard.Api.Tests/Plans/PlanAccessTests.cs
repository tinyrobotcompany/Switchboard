using System.Net;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// #168, PSEC-01: every Plan endpoint is behind the existing token, Host and Origin checks (ADR-0004), refused exactly
/// as an existing endpoint is, and never with any plan content.
/// </summary>
public sealed class PlanAccessTests : IDisposable
{
    private const string ExistingEndpoint = "/api/sessions/older";

    private readonly PlanStateFolder state = new();
    private readonly SwitchboardFactory factory;

    public PlanAccessTests()
    {
        state.AddFixture("good/plant-care-a2");
        factory = new SwitchboardFactory(state.Root);
    }

    public void Dispose()
    {
        factory.Dispose();
        state.Dispose();
    }

    public static TheoryData<string> PlanEndpoints => new() { "/api/plans", "/api/plans/plant-care", "/api/plans/no-such-plan" };

    [Theory]
    [MemberData(nameof(PlanEndpoints))]
    public async Task Without_the_session_cookie_every_plan_endpoint_answers_401(string path)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var path in new[] { "/api/plans", "/api/plans/plant-care" })
        {
            foreach (var refusal in new[] { "no cookie", "a wrong cookie", "a wrong host", "a rebinding host", "a foreign origin on a post", "no origin on a post", "a foreign websocket", "a foreign origin on a get" })
            {
                data.Add(path, refusal);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_plan_endpoint_is_refused_exactly_as_an_existing_endpoint(string path, string refusal)
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);

        using var existing = await client.SendAsync(Request(ExistingEndpoint, refusal, secret));
        using var plan = await client.SendAsync(Request(path, refusal, secret));

        Assert.Equal(existing.StatusCode, plan.StatusCode);
        if (plan.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            Assert.Empty(await plan.Content.ReadAsByteArrayAsync());
        }
    }

    [Fact]
    public async Task The_refusals_are_the_expected_ones()
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request("/api/plans", "no cookie", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request("/api/plans", "a wrong cookie", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("/api/plans", "a wrong host", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("/api/plans", "a rebinding host", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("/api/plans", "a foreign origin on a post", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("/api/plans", "no origin on a post", secret))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("/api/plans", "a foreign websocket", secret))).StatusCode);
    }

    private static HttpRequestMessage Request(string path, string refusal, string secret)
    {
        var method = refusal.Contains("post", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get;
        var url = refusal switch
        {
            "a wrong host" => $"http://127.0.0.1:4820{path}",
            "a rebinding host" => $"http://attacker.example:{SwitchboardFactory.Port}{path}",
            _ => path,
        };
        var request = new HttpRequestMessage(method, url);
        if (refusal == "a wrong cookie")
        {
            request.Headers.Add("Cookie", $"{SwitchboardFactory.CookieName}=not-the-secret");
        }
        else if (refusal != "no cookie")
        {
            request.Headers.Add("Cookie", $"{SwitchboardFactory.CookieName}={secret}");
        }

        if (refusal is "a foreign origin on a post" or "a foreign websocket" or "a foreign origin on a get")
        {
            request.Headers.Add("Origin", "http://attacker.example");
        }

        if (refusal == "a foreign websocket")
        {
            request.Headers.Add("Connection", "Upgrade");
            request.Headers.Add("Upgrade", "websocket");
        }

        return request;
    }
}
