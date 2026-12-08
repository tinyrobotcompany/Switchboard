using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Terminals;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// End to end (ADR-0002 validation): the real server and a real tmux running `sh` on a throwaway socket. A browser
/// types `echo hi` over the WebSocket and sees `hi` come back.
/// </summary>
public sealed class TerminalSocketTmuxTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();
    private readonly string project = Directory.CreateTempSubdirectory("switchboard-project-").FullName;

    public void Dispose()
    {
        Run("tmux", "-L", factory.TmuxSocket, "kill-server");
        var uid = Run("id", "-u").Trim();
        File.Delete(Path.Combine(Environment.GetEnvironmentVariable("TMUX_TMPDIR") ?? "/tmp", $"tmux-{uid}", factory.TmuxSocket));
        Directory.Delete(project, recursive: true);
        factory.Dispose();
    }

    [Fact]
    public async Task Typing_echo_hi_in_the_browser_shows_hi()
    {
        // The server's own host on the same socket would start the real agent, so the test starts `sh` itself.
        var shell = await new TmuxTerminalHost(new TmuxOptions
        {
            Socket = factory.TmuxSocket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = ["sh"] },
            NewSessionArguments = new Dictionary<AgentKind, IReadOnlyList<string>>(), // sh takes no session id.
        }).StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        var sockets = factory.Server.CreateWebSocketClient();
        sockets.ConfigureRequest = request =>
        {
            request.Headers.Origin = SwitchboardFactory.LocalOrigin;
            request.Headers.Cookie = $"{SwitchboardFactory.CookieName}={secret}";
        };
        using var socket = await sockets.ConnectAsync(
            new Uri($"ws://127.0.0.1:{SwitchboardFactory.Port}/api/terminals/{shell.Id}/socket"), CancellationToken.None);
        var screen = await TerminalSocketTests.ReceiveTextAsync(socket);
        Assert.StartsWith("\u001b[H\u001b[2J", screen, StringComparison.Ordinal);

        await socket.SendAsync("echo hi\r"u8.ToArray(), WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

        var seen = new StringBuilder();
        while (!seen.ToString().Contains("hi\r\n", StringComparison.Ordinal))
        {
            seen.Append(await TerminalSocketTests.ReceiveTextAsync(socket));
        }
    }

    private static string Run(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return output;
    }
}
