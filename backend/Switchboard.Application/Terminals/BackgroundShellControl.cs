using System.Text;
using System.Text.RegularExpressions;
using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Terminals;

/// <summary>Stops one known shell through Claude's native task dialog, never through an inferred process ID.</summary>
public sealed class BackgroundShellControl(ITerminalHost host, SessionCatalog sessions, TerminalInputGate input)
{
    /// <returns>Null when the stop key was delivered to the verified dialog; otherwise why nothing was stopped.
    /// Completion is confirmed separately by the transcript's task notification.</returns>
    public async Task<string?> StopAsync(string terminalId, string taskId, CancellationToken cancellationToken)
    {
        if (taskId.Length is < 1 or > 64 || !taskId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            return "Invalid shell ID.";
        if (host is not ITerminalScreens screens) return "This terminal cannot control individual shells.";

        using var lease = await input.EnterAsync(terminalId, cancellationToken);
        var terminal = (await host.ListAsync(cancellationToken)).SingleOrDefault(t => t.Id == terminalId);
        if (terminal is not { Agent: AgentKind.ClaudeCode, SessionId: { } sessionId })
            return "This Claude terminal is no longer available.";
        var session = sessions.Snapshot().SingleOrDefault(s => s.Id == sessionId);
        if (session?.BackgroundShells?.Any(s => s.Id == taskId) != true)
            return "That shell is no longer listed for this agent.";
        var command = sessions.UniqueBackgroundShellCommand(sessionId, taskId);
        if (command is null) return "That shell is missing or shares its command with another shell. Check /tasks in the terminal.";
        if (!CanControl(session))
            return "The agent is busy or needs your answer. Stop the shell after that, or use /tasks in its terminal.";
        if (!ShellControlScreen.Ready(await screens.ScreenAsync(terminalId, cancellationToken)))
            return "The terminal must be at an empty prompt. Finish or clear its input, then try again.";

        await using var connection = await host.AttachAsync(terminalId, cancellationToken);
        if (connection is null) return "The terminal ended before the shell could be stopped.";
        cancellationToken.ThrowIfCancellationRequested();
        // Once the native dialog is requested, complete the bounded transaction even if the browser disconnects.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await connection.SendAsync(Encoding.UTF8.GetBytes($"/tasks {taskId}\r"), timeout.Token);
            while (true)
            {
                var screen = await screens.ScreenAsync(terminalId, timeout.Token);
                if (ShellControlScreen.IsShell(screen, command))
                {
                    var current = sessions.Snapshot().SingleOrDefault(s => s.Id == sessionId);
                    if (!CanControl(current) || sessions.UniqueBackgroundShellCommand(sessionId, taskId) != command)
                        return "The agent changed state. No stop was sent; check its terminal.";
                    await connection.SendAsync("x"u8.ToArray(), timeout.Token);
                    return null;
                }
                if (screen is null || ShellControlScreen.HasStopControl(screen))
                    return "The shell dialog did not match. No stop was sent; check the terminal.";
                await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return "Claude did not show the expected shell controls. Check the terminal; the stop was not confirmed.";
        }
        catch (TerminalHostException)
        {
            return "The terminal could not complete the stop request. Check the shell before trying again.";
        }
    }

    private static bool CanControl(SessionSnapshot? session) =>
        session is { NeedsAttention: false, CurrentTool: null, ScreenActivity: null };
}

/// <summary>The native task-detail frame observed in Claude Code 2.1.346. Unknown frames fail closed.</summary>
internal static partial class ShellControlScreen
{
    private const string Footer = "← to go back · x to stop · enter/space to close · esc to close";

    public static bool Ready(string? screen)
    {
        if (screen is null || AgentScreen.Dialog(screen) is not null || AgentScreen.Activity(screen) is not null) return false;
        var lines = screen.TrimEnd().Split('\n').Select(l => l.Trim()).ToArray();
        var prompt = Array.FindLastIndex(lines, l => l.StartsWith('❯'));
        if (prompt < 1 || prompt < lines.Length - 5 || HasStopControl(screen) || lines[prompt] != "❯" || !Border(lines[prompt - 1])) return false;
        var below = lines.Skip(prompt + 1).FirstOrDefault(l => l.Length > 0);
        return below is not null && Border(below);
    }

    public static bool HasStopControl(string screen) => screen.TrimEnd().EndsWith(Footer, StringComparison.Ordinal);

    public static bool IsShell(string? screen, string command)
    {
        if (screen is null || !HasStopControl(screen) || command == "Background shell") return false;
        var lines = screen.Split('\n');
        var border = Array.FindLastIndex(lines, l => l.Trim() is { Length: >= 4 } text && text.All(c => c == '▔'));
        if (border < 0) return false;
        var detail = string.Join('\n', lines.Skip(border + 1));
        if (!detail.Split('\n').Any(l => l.Trim() == "shell") || !Running().IsMatch(detail)) return false;
        var shown = Command().Match(detail);
        return shown.Success && Space().Replace(shown.Groups[1].Value, " ").Trim() == Space().Replace(command, " ").Trim();
    }

    private static bool Border(string line) => line.Length >= 4 && line.All(c => c == '─');
    [GeneratedRegex(@"(?m)^\s*Status:\s+running\s*$")] private static partial Regex Running();
    [GeneratedRegex(@"(?s)\n\s*Command:\s*(.*?)\n\s*Output\s*\n")] private static partial Regex Command();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
