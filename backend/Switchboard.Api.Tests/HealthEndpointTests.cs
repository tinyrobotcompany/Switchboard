using System.Net;
using System.Text.Json;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests;

public sealed class HealthEndpointTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task Get_health_returns_ok_status_as_json_without_a_cookie()
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.Single(json.RootElement.EnumerateObject());
    }
}
