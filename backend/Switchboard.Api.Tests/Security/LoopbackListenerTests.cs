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
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
