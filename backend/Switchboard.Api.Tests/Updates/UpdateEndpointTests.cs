using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Updates;

namespace Switchboard.Api.Tests.Updates;

/// <summary>
/// The update notice (Simon, 2026-12-09): the page asks the local server, which asks GitHub at most once a day
/// (ADR-0004 rule 8). An installed Switchboard knows its version from the package; run from source it has none.
/// </summary>
public sealed class UpdateEndpointTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();
    private readonly FakeFeed feed = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task An_installed_switchboard_says_when_a_newer_release_exists()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);

        var body = await GetAsync(Host(version: "0.23.1"));

        Assert.Equal(
            """{"current":"0.23.1","latest":"0.24.0","available":true,"releaseUrl":"https://github.com/tinyrobotcompany/Switchboard/releases/tag/v0.24.0"}""",
            body);
    }

    [Fact]
    public async Task Up_to_date_it_offers_nothing()
    {
        feed.Latest = new ReleaseVersion(0, 23, 1);

        var body = await GetAsync(Host(version: "0.23.1"));

        Assert.Equal("""{"current":"0.23.1","latest":"0.23.1","available":false,"releaseUrl":null}""", body);
    }

    [Fact]
    public async Task Run_from_source_it_never_asks_GitHub()
    {
        var body = await GetAsync(Host(version: null));

        Assert.Equal("""{"current":null,"latest":null,"available":false,"releaseUrl":null}""", body);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task Turned_off_it_never_asks_GitHub()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);

        var body = await GetAsync(Host(version: "0.23.1", updateCheck: "false"));

        Assert.Equal("""{"current":null,"latest":null,"available":false,"releaseUrl":null}""", body);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task Page_loads_and_restarts_within_the_day_ask_once()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        using (var first = Host(version: "0.23.1"))
        {
            await GetAsync(first);
            await GetAsync(first);
        }

        using var restarted = new SwitchboardFactory(factory.StateDirectory);
        await GetAsync(Host(version: "0.23.1", start: restarted));

        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task The_notice_needs_the_session_cookie()
    {
        using var app = Host(version: "0.23.1");
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(SwitchboardFactory.LocalOrigin),
            HandleCookies = false,
        });

        using var response = await client.GetAsync(new Uri("/api/update", UriKind.Relative));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, feed.Calls);
    }

    private WebApplicationFactory<Program> Host(string? version, string? updateCheck = null, SwitchboardFactory? start = null) =>
        (start ?? factory).WithWebHostBuilder(builder =>
        {
            if (version is not null)
            {
                builder.UseSetting("Switchboard:Version", version);
            }

            if (updateCheck is not null)
            {
                builder.UseSetting("Switchboard:UpdateCheck", updateCheck);
            }

            builder.ConfigureTestServices(services => services.AddSingleton<IReleaseFeed>(feed));
        });

    private async Task<string> GetAsync(WebApplicationFactory<Program> app)
    {
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(SwitchboardFactory.LocalOrigin),
            HandleCookies = false,
        });
        _ = app.Server;
        using var session = await SwitchboardFactory.PostSessionAsync(client, File.ReadAllText(factory.TokenPath));
        var secret = Assert.Single(session.Headers.GetValues("Set-Cookie")).Split(';')[0][(SwitchboardFactory.CookieName.Length + 1)..];
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/update"), secret);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore); // Each hourly ask reaches the server, never a cached answer.
        return await response.Content.ReadAsStringAsync();
    }

    private sealed class FakeFeed : IReleaseFeed
    {
        public ReleaseVersion? Latest { get; set; }

        public int Calls { get; private set; }

        public Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Latest);
        }
    }
}
