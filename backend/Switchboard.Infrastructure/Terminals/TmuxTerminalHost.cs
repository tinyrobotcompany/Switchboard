using System.Diagnostics;
using System.Globalization;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Terminals;

/// <summary>Where Switchboard's own tmux server listens and which command starts each agent (ADR-0002).</summary>
public sealed class TmuxOptions
{
    /// <summary>The <c>tmux -L</c> socket name. Never the default server, which belongs to Simon.</summary>
    public string Socket { get; init; } = "switchboard";

    public string Executable { get; init; } = "tmux";

    /// <summary>
    /// The fixed command that starts each agent. tmux runs a one-element command through its shell and a longer one
    /// directly, so these are constants of Switchboard, never input from the page. Tests replace the agents with
    /// <c>sh</c>.
    /// </summary>
    public IReadOnlyDictionary<AgentKind, IReadOnlyList<string>> Commands { get; init; } = new Dictionary<AgentKind, IReadOnlyList<string>>
    {
        [AgentKind.ClaudeCode] = ["claude"],
        [AgentKind.Codex] = ["codex"],
    };
}

/// <summary>A tmux command failed in a way Switchboard does not expect.</summary>
public sealed class TmuxException(string message) : Exception(message);

/// <summary>
/// Runs agents on Switchboard's own tmux server (<c>tmux -L switchboard</c>). Every value reaches tmux as its own
/// argument, never through a shell. Each session records its agent in a tmux user option, so a restarted
/// Switchboard adopts the earlier sessions by listing them, and sessions it did not start are ignored.
/// </summary>
public sealed class TmuxTerminalHost(TmuxOptions options) : ITerminalHost
{
    private const string AgentOption = "@switchboard-agent";
    private const int MaxSize = 1000;
    private const char Separator = '\t';
    private const string ListFormat = "#{session_name}\t#{" + AgentOption + "}\t#{session_created}\t#{pane_dead}\t#{session_path}";

    public async Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        // tmux lists one session per line, so a control character such as a newline would split the folder's record.
        if (!Path.IsPathFullyQualified(start.ProjectDirectory) || !Directory.Exists(start.ProjectDirectory)
            || start.ProjectDirectory.Any(char.IsControl))
        {
            throw new ArgumentException("The project folder must be an existing absolute path without control characters.", nameof(start));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(start.Columns, 1, nameof(start));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start.Columns, MaxSize, nameof(start));
        ArgumentOutOfRangeException.ThrowIfLessThan(start.Rows, 1, nameof(start));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start.Rows, MaxSize, nameof(start));

        var id = Guid.NewGuid().ToString("D");
        var target = $"={id}:";
        // One tmux call, so the session keeps its terminal and records its agent before an agent that ends at once
        // could close it. The ";" arguments separate the tmux commands.
        string[] arguments =
        [
            "new-session", "-d", "-s", id, "-c", start.ProjectDirectory,
            "-x", Number(start.Columns), "-y", Number(start.Rows), "--", .. options.Commands[start.Agent], ";",
            "set-option", "-w", "-t", target, "remain-on-exit", "on", ";",
            "set-option", "-t", target, AgentOption, start.Agent.ToString(),
        ];
        // Once tmux is asked, the start is finished rather than abandoned, so a cancelled request never leaves an
        // agent running that its caller believes did not start.
        cancellationToken.ThrowIfCancellationRequested();
        var result = await RunAsync(arguments, CancellationToken.None);
        if (result.ExitCode != 0)
        {
            throw Failure("new-session", result);
        }

        return (await ListAsync(CancellationToken.None)).Single(terminal => terminal.Id == id);
    }

    public async Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(["list-sessions", "-F", ListFormat], cancellationToken);
        if (result.ExitCode != 0)
        {
            // Before the first agent starts, or after the last one is stopped, there is no server: tmux says so, or
            // (3.8) finds no socket. Any other error, such as a socket Switchboard may not open, is reported rather
            // than taken for "no agents".
            return result.Error.Contains("no server running", StringComparison.Ordinal)
                || (result.Error.Contains("error connecting to", StringComparison.Ordinal)
                    && result.Error.Contains("(No such file or directory)", StringComparison.Ordinal))
                ? []
                : throw Failure("list-sessions", result);
        }

        return [.. result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse).OfType<OwnedTerminal>()];
    }

    public async Task<bool> StopAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(id, "D", out _) || !(await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id))
        {
            return false;
        }

        var result = await RunAsync(["kill-session", "-t", $"={id}"], cancellationToken);
        if (result.ExitCode == 0)
        {
            return true;
        }

        // It may have ended since the check above, for example through a second stop request.
        return (await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id) ? throw Failure("kill-session", result) : false;
    }

    /// <summary>One line of <see cref="ListFormat"/>, or null for a session Switchboard did not start.</summary>
    private static OwnedTerminal? Parse(string line)
    {
        var fields = line.Split(Separator, 5); // The folder comes last, so a tab in it stays in it.
        if (fields.Length != 5)
        {
            return null;
        }

        var agent = Enum.GetValues<AgentKind>().Cast<AgentKind?>().FirstOrDefault(kind => kind.ToString() == fields[1]);
        return agent is { } kind
            ? new OwnedTerminal(
                fields[0],
                kind,
                fields[4],
                DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2], CultureInfo.InvariantCulture)),
                Exited: fields[3] == "1")
            : null;
    }

    private async Task<TmuxResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(options.Executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // -f /dev/null: Switchboard's server ignores ~/.tmux.conf, so Simon's settings cannot change its behaviour.
        foreach (var argument in (string[])["-L", options.Socket, "-f", "/dev/null", .. arguments])
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new TmuxException($"{options.Executable} did not start.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new TmuxResult(process.ExitCode, await output, await error);
    }

    private static TmuxException Failure(string command, TmuxResult result) =>
        new($"tmux {command} failed with exit code {result.ExitCode}: {result.Error.Trim()}");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed record TmuxResult(int ExitCode, string Output, string Error);
}
