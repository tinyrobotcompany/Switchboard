using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Ui;

/// <summary>SWB-042 (#36): the exported UI is served from its folder only, and every response carries the policy.</summary>
public sealed class StaticUiTests : IDisposable
{
    private readonly UiFixture ui = new();
    private readonly SwitchboardFactory factory;

    public StaticUiTests() => factory = new SwitchboardFactory { UiRoot = ui.Root };

    public void Dispose()
    {
        factory.Dispose();
        ui.Dispose();
    }

    [Theory]
    [InlineData("/", "<h1>Switchboard</h1>")]
    [InlineData("/_next/static/app.js", "console.log('app');")]
    [InlineData("/sessions/", UiFixture.NestedScript)]
    public async Task Ui_files_load_without_the_cookie(string path, string expected)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/sessions/")]
    public async Task A_page_is_always_checked_for_a_new_copy_so_an_update_shows_at_once(string path)
    {
        // Simon (2026-12-09): after upgrading to 0.25.2, Chrome kept showing the old page, which loads the old code.
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoCache, $"{path} may be reused without asking the server");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/_next/static/app.js")]
    [InlineData("/missing.html")]
    [InlineData("/api/health")]
    [InlineData("/api/sessions")]
    public async Task Every_response_carries_the_policy_with_the_page_hashes_and_the_security_headers(string path)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.StartsWith("default-src 'self'; connect-src 'self'; script-src 'self' 'sha256-", policy, StringComparison.Ordinal);
        Assert.Contains(UiFixture.HashOf(UiFixture.IndexScript), policy, StringComparison.Ordinal);
        Assert.EndsWith("; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'", policy, StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Theory]
    [InlineData("/.env")]
    [InlineData("/.hidden.js")]
    [InlineData("/missing.html")]
    public async Task Dot_files_and_missing_files_are_not_found(string path)
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Files_under_api_in_the_ui_folder_never_answer_for_the_api()
    {
        using var client = factory.CreateLocalClient();

        using var health = await client.GetAsync("/api/health");
        using var sessions = await client.GetAsync("/api/sessions/");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("\"status\":\"ok\"", await health.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, sessions.StatusCode);
        var signedIn = await factory.SignInAsync(client);
        using var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/sessions/"), signedIn);
        using var authorised = await client.SendAsync(request);
        Assert.DoesNotContain("shadowing", await authorised.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_ui_folder_the_page_is_not_found_and_the_api_still_answers()
    {
        using var bare = new SwitchboardFactory();
        using var client = bare.CreateLocalClient();

        using var page = await client.GetAsync("/");
        using var health = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(
            "default-src 'self'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'",
            Assert.Single(health.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public void A_configured_ui_folder_that_does_not_exist_stops_the_start()
    {
        using var state = new TemporaryState();
        var missing = Path.Combine(ui.Root, "not-built");

        var error = Assert.ThrowsAny<Exception>(() => SwitchboardServer.Create(
            [$"--Switchboard:StateDirectory={state.Path}", $"--Switchboard:UiRoot={missing}"]));

        Assert.Contains("Switchboard:UiRoot", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/../secret.txt")]
    [InlineData("/%2e%2e/secret.txt")]
    [InlineData("/%2E%2E%2Fsecret.txt")]
    [InlineData("/..%2fsecret.txt")]
    [InlineData("/..%5csecret.txt")]
    [InlineData("/_next/../../secret.txt")]
    [InlineData("/_next/%2e%2e/%2e%2e/secret.txt")]
    [InlineData("/%252e%252e/secret.txt")]
    public async Task Traversal_out_of_the_ui_folder_is_refused_on_a_real_socket(string path)
    {
        var (status, body) = await GetRawAsync(path);

        Assert.NotEqual(HttpStatusCode.OK, status);
        Assert.DoesNotContain(UiFixture.SecretText, body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/_next/../_next/static/app.js")]
    [InlineData("/_next/%2e%2e/_next/static/app.js")]
    public async Task Dot_segments_that_stay_inside_the_ui_folder_still_load_so_the_raw_paths_arrive(string path)
    {
        var (status, body) = await GetRawAsync(path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("console.log", body, StringComparison.Ordinal);
    }

    private async Task<(HttpStatusCode Status, string Body)> GetRawAsync(string path)
    {
        var port = FreeLoopbackPort();
        using var state = new TemporaryState();
        await using var app = SwitchboardServer.Create(
        [
            $"--Switchboard:Port={port.ToString(CultureInfo.InvariantCulture)}",
            $"--Switchboard:StateDirectory={state.Path}",
            $"--Switchboard:UiRoot={ui.Root}",
            .. state.EmptyLogFolders,
        ]);
        await app.StartAsync();

        // Sent exactly as written: HttpClient would otherwise resolve the dot segments itself.
        var target = new Uri($"http://127.0.0.1:{port}{path}", new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        using var client = new HttpClient();
        using var response = await client.GetAsync(target);
        var body = await response.Content.ReadAsStringAsync();
        await app.StopAsync();
        return (response.StatusCode, body);
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private sealed class TemporaryState : IDisposable
    {
        public string Path { get; } = TemporaryDirectory.Create();

        /// <summary>Empty log folders, so a started server never reads the real ~/.claude or ~/.codex logs.</summary>
        public string[] EmptyLogFolders =>
        [
            $"--Switchboard:Logs:ClaudeProjectsRoot={System.IO.Path.Combine(Path, "claude")}",
            $"--Switchboard:Logs:CodexSessionsRoot={System.IO.Path.Combine(Path, "codex")}",
        ];

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
