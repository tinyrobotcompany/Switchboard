using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Updates;
using Switchboard.Application.Updates;

namespace Switchboard.Api.Tests.Updates;

/// <summary>
/// The update notice (Simon, 2026-12-09): the server asks GitHub as it starts, then at most once a day while it runs
/// (ADR-0004 rule 8); the page asks the server, and the terminal shows a newer release too. An installed Switchboard knows its version from the package; run from source it has none.
/// </summary>
public sealed class UpdateEndpointTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();
    private readonly FakeFeed feed = new();
    private readonly StringWriter terminal = new();

    public void Dispose()
    {
        factory.Dispose();
        terminal.Dispose();
    }

    [Fact]
    public async Task An_installed_switchboard_says_when_a_newer_release_exists()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);

        var body = await GetAsync(Host(version: "0.23.1"));

        Assert.Equal(
            """{"current":"0.23.1","latest":"0.24.0","available":true,"releaseUrl":"https://github.com/tinyrobotcompany/Switchboard/releases/tag/v0.24.0","installCommand":null}""",
            body);
    }

    [Fact]
    public async Task Installed_with_apt_the_page_and_the_terminal_get_the_apt_command()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        using var app = Host(version: "0.23.1", installer: "apt");

        var body = await GetAsync(app);

        Assert.Equal(
            """{"current":"0.23.1","latest":"0.24.0","available":true,"releaseUrl":"https://github.com/tinyrobotcompany/Switchboard/releases/tag/v0.24.0","installCommand":"sudo apt update && sudo apt upgrade switchboard"}""",
            body);
        Assert.Contains("install it with sudo apt update && sudo apt upgrade switchboard", terminal.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Installed_with_apt_and_up_to_date_it_offers_no_command()
    {
        feed.Latest = new ReleaseVersion(0, 23, 1);

        var body = await GetAsync(Host(version: "0.23.1", installer: "apt"));

        Assert.Equal("""{"current":"0.23.1","latest":"0.23.1","available":false,"releaseUrl":null,"installCommand":null}""", body);
    }

    [Fact]
    public async Task Up_to_date_it_offers_nothing()
    {
        feed.Latest = new ReleaseVersion(0, 23, 1);

        var body = await GetAsync(Host(version: "0.23.1"));

        Assert.Equal("""{"current":"0.23.1","latest":"0.23.1","available":false,"releaseUrl":null,"installCommand":null}""", body);
    }

    [Fact]
    public async Task Run_from_source_it_never_asks_GitHub()
    {
        var body = await GetAsync(Host(version: null));

        Assert.Equal("""{"current":null,"latest":null,"available":false,"releaseUrl":null,"installCommand":null}""", body);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task Turned_off_it_never_asks_GitHub()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);

        var body = await GetAsync(Host(version: "0.23.1", updateCheck: "false"));

        Assert.Equal("""{"current":null,"latest":null,"available":false,"releaseUrl":null,"installCommand":null}""", body);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task Each_start_asks_once_however_many_pages_ask()
    {
        feed.Latest = new ReleaseVersion(0, 24, 0);
        using (var first = Host(version: "0.23.1"))
        {
            await GetAsync(first);
            await GetAsync(first);
        }

        Assert.Equal(1, feed.Calls);
        using var restarted = new SwitchboardFactory(factory.StateDirectory);
        await GetAsync(Host(version: "0.23.1", start: restarted));

        Assert.Equal(2, feed.Calls); // Each run of switchboard asks again (Simon, 2026-12-09).
    }

    [Fact]
    public async Task Starting_shows_a_newer_release_in_the_terminal_before_any_page_asks()
    {
        feed.Latest = new ReleaseVersion(0, 25, 0);
        using var app = Host(version: "0.24.1");

        _ = app.Server; // Started, and no page has asked.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (terminal.ToString().Length == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal(
            "Switchboard 0.25.0 is available (you have 0.24.1): stop Switchboard with Ctrl+C and run switchboard to install it." + Environment.NewLine,
            terminal.ToString());
        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task A_terminal_that_cannot_be_written_never_stops_switchboard()
    {
        feed.Latest = new ReleaseVersion(0, 25, 0);
        using var app = Host(version: "0.24.1", writer: new BrokenWriter());
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(SwitchboardFactory.LocalOrigin) });

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (feed.Calls == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        await Task.Delay(200); // Time for a failed announcement to stop the host, as an unhandled one would.
        using var response = await client.GetAsync(new Uri("/api/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
        Assert.Contains(factory.Logs.Entries, e => e.StartsWith("Warning Switchboard.Api.Updates.UpdateAnnouncer", StringComparison.Ordinal)
            && e.Contains("Broken pipe", StringComparison.Ordinal)); // Kept running, but not silently (Codex review of #120).
    }

    [Fact]
    public async Task Up_to_date_the_terminal_says_nothing()
    {
        feed.Latest = new ReleaseVersion(0, 24, 1);

        await GetAsync(Host(version: "0.24.1"));

        Assert.Equal(1, feed.Calls);
        Assert.Equal("", terminal.ToString());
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
    }

    private WebApplicationFactory<Program> Host(
        string? version, string? updateCheck = null, SwitchboardFactory? start = null, TextWriter? writer = null, string? installer = null) =>
        (start ?? factory).WithWebHostBuilder(builder =>
        {
            if (installer is not null)
            {
                builder.UseSetting("Switchboard:Installer", installer);
            }

            if (version is not null)
            {
                builder.UseSetting("Switchboard:Version", version);
            }

            if (updateCheck is not null)
            {
                builder.UseSetting("Switchboard:UpdateCheck", updateCheck);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IReleaseFeed>(feed);
                services.AddSingleton(new UpdateTerminal(writer ?? TextWriter.Synchronized(terminal)));
            });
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

    /// <summary>A terminal that was closed: every write fails.</summary>
    private sealed class BrokenWriter : StringWriter
    {
        public override Task WriteLineAsync(string? value) => throw new IOException("Broken pipe");

        public override void WriteLine(string? value) => throw new IOException("Broken pipe");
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
