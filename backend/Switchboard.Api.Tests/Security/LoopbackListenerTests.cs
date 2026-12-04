using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Switchboard.Api.Security;

namespace Switchboard.Api.Tests.Security;

/// <summary>ADR-0004 §1: Kestrel listens on 127.0.0.1 only, on the configured port, whatever else is configured.</summary>
public sealed class LoopbackListenerTests : IDisposable
{
    private readonly string stateDirectory = TemporaryDirectory.Create();

    public void Dispose() => Directory.Delete(stateDirectory, recursive: true);

    [Fact]
    public void The_default_port_is_4820_and_the_default_state_directory_is_dot_switchboard_in_home()
    {
        var options = new LocalServerOptions();

        Assert.Equal(4820, options.Port);
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".switchboard"),
            options.StateDirectory);
    }

    [Fact]
    public async Task The_server_listens_on_127_0_0_1_and_the_configured_port_only()
    {
        var port = FreeLoopbackPort();
        await using var app = SwitchboardServer.Create([.. Settings(port)]);

        await app.StartAsync();

        Assert.Equal([$"http://127.0.0.1:{port}"], app.Urls);
        using var client = new HttpClient();
        using var response = await client.GetAsync($"http://127.0.0.1:{port}/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task Wildcard_urls_and_kestrel_endpoints_from_configuration_are_ignored()
    {
        var port = FreeLoopbackPort();
        string[] wildcards =
        [
            $"--urls=http://0.0.0.0:{FreeLoopbackPort()};http://[::]:{FreeLoopbackPort()}",
            "--preferHostingUrls=true",
            $"--Kestrel:Endpoints:Wild:Url=http://0.0.0.0:{FreeLoopbackPort()}",
        ];
        await using var app = SwitchboardServer.Create([.. Settings(port), .. wildcards]);

        await app.StartAsync();

        Assert.Equal([$"http://127.0.0.1:{port}"], app.Urls);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("/api%2Fsessions")]
    [InlineData("/api%2fsessions")]
    [InlineData("/API%2Fsessions")]
    [InlineData("//api/sessions")]
    [InlineData("/api%5Csessions")]
    [InlineData("/%61pi/sessions")]
    public async Task An_encoded_or_doubled_slash_cannot_skip_the_cookie_check_on_a_real_socket(string path)
    {
        var port = FreeLoopbackPort();
        await using var app = SwitchboardServer.Create([.. Settings(port)]);
        await app.StartAsync();

        using var client = new HttpClient();
        using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}{path}", UriKind.Absolute));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task A_second_start_on_a_port_in_use_fails_and_leaves_the_running_server_token()
    {
        var port = FreeLoopbackPort();
        await using var running = SwitchboardServer.Create([.. Settings(port)]);
        await running.StartAsync();
        var tokenPath = Path.Combine(stateDirectory, "token");
        var runningToken = File.ReadAllText(tokenPath);

        await using var second = SwitchboardServer.Create([.. Settings(port)]);
        await Assert.ThrowsAnyAsync<IOException>(() => second.StartAsync());

        Assert.Equal(runningToken, File.ReadAllText(tokenPath));
        await running.StopAsync();
    }

    [Fact]
    public async Task A_token_that_cannot_be_written_stops_the_start()
    {
        var blocked = Path.Combine(stateDirectory, "not-a-directory");
        File.WriteAllText(blocked, "");
        await using var app = SwitchboardServer.Create(
            [$"--Switchboard:Port={FreeLoopbackPort()}", $"--Switchboard:StateDirectory={blocked}", .. EmptyLogFolders()]);

        await Assert.ThrowsAnyAsync<IOException>(() => app.StartAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void An_out_of_range_port_stops_the_start(int port)
    {
        var error = Assert.ThrowsAny<Exception>(() => SwitchboardServer.Create([.. Settings(port)]));

        Assert.Contains("Switchboard:Port", error.Message, StringComparison.Ordinal);
    }

    private IEnumerable<string> Settings(int port)
    {
        yield return $"--Switchboard:Port={port.ToString(CultureInfo.InvariantCulture)}";
        yield return $"--Switchboard:StateDirectory={stateDirectory}";
        foreach (var setting in EmptyLogFolders())
        {
            yield return setting;
        }
    }

    /// <summary>Empty log folders, so a started server never reads the real ~/.claude or ~/.codex logs.</summary>
    private IEnumerable<string> EmptyLogFolders() =>
    [
        $"--Switchboard:Logs:ClaudeProjectsRoot={Path.Combine(stateDirectory, "claude")}",
        $"--Switchboard:Logs:CodexSessionsRoot={Path.Combine(stateDirectory, "codex")}",
    ];

    private static int FreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
