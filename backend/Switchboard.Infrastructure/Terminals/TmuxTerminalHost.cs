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

    /// <summary>How long one tmux call may take. A tmux that does not answer by then is ended and reported.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The fixed command that starts each agent. tmux runs a one-element command through its shell and a longer one
    /// directly, so these are constants of Switchboard, never input from the page. Tests replace the agents with
    /// <c>sh</c>.
    /// </summary>
    public IReadOnlyDictionary<AgentKind, IReadOnlyList<string>> Commands { get; init; } = new Dictionary<AgentKind, IReadOnlyList<string>>
    {
        [AgentKind.ClaudeCode] = ["claude"],
        // Inline, not full screen: full screen, Codex left tmux no scrollback to scroll up through (Simon, 2026-12-10).
        [AgentKind.Codex] = ["codex", "--no-alt-screen"],
    };

    /// <summary>
    /// What follows the command to give a new session an id Switchboard chooses, so it knows which session its terminal
    /// runs; the id comes last. Codex has no such option.
    /// </summary>
    public IReadOnlyDictionary<AgentKind, IReadOnlyList<string>> NewSessionArguments { get; init; } = new Dictionary<AgentKind, IReadOnlyList<string>>
    {
        [AgentKind.ClaudeCode] = ["--session-id"],
    };

    /// <summary>What follows the command to continue an earlier session; the session id comes last.</summary>
    public IReadOnlyDictionary<AgentKind, IReadOnlyList<string>> ResumeArguments { get; init; } = new Dictionary<AgentKind, IReadOnlyList<string>>
    {
        [AgentKind.ClaudeCode] = ["--resume"],
        [AgentKind.Codex] = ["resume"],
    };
}

/// <summary>A tmux command failed in a way Switchboard does not expect.</summary>
public sealed class TmuxException(string message) : TerminalHostException(message);

/// <summary>
/// Runs agents on Switchboard's own tmux server (<c>tmux -L switchboard</c>). Every value reaches tmux as its own
/// argument, never through a shell. Each session records its agent in a tmux user option, so a restarted
/// Switchboard adopts the earlier sessions by listing them, and sessions it did not start are ignored. The server
/// itself is marked when Switchboard creates it (with <c>-f /dev/null</c>, so <c>~/.tmux.conf</c> does not apply);
/// a server on the socket without the mark, for example one started by hand, is refused rather than used.
/// </summary>
public sealed class TmuxTerminalHost(TmuxOptions options) : ITerminalHost, ITerminalScreens, ITerminalTyping
{
    private const string AgentOption = "@switchboard-agent";
    private const string SessionOption = "@switchboard-session";
    private const string ServerOption = "@switchboard-server";
    private const int MaxSize = 1000;
    private const char Separator = '\t';
    // pane_dead is 1 only for a terminal started before issue #24 was decided, with remain-on-exit on.
    private const string ListFormat =
        "#{session_name}\t#{" + AgentOption + "}\t#{session_created}\t#{pane_dead}\t#{" + SessionOption + "}\t#{session_path}";

    public async Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        // tmux lists one session per line, so a control character such as a newline would split the folder's record.
        if (!Path.IsPathFullyQualified(start.ProjectDirectory) || !Directory.Exists(start.ProjectDirectory)
            || start.ProjectDirectory.Any(char.IsControl))
        {
            throw new ArgumentException("The project folder must be an existing absolute path without control characters.", nameof(start));
        }

        // A session id only, so nothing else can reach the agent's command line.
        if (start.Resume is { } resume && !Guid.TryParseExact(resume, "D", out _))
        {
            throw new ArgumentException("A resume names a session by its id.", nameof(start));
        }

        // A chosen id is a tmux session name and target, so only an id of the form Switchboard makes; a first message
        // is one argument, so no control character can end or split it.
        if (start.Id is { } chosen && !Guid.TryParseExact(chosen, "D", out _))
        {
            throw new ArgumentException("A terminal is named by an id.", nameof(start));
        }

        // A first message that starts with "-" would reach the agent as an option, never as its prompt.
        if (start.FirstMessage is { } first && (first.Length == 0 || first.Any(char.IsControl) || first.StartsWith('-')))
        {
            throw new ArgumentException("A first message is one line of text that does not start with -.", nameof(start));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(start.Columns, 1, nameof(start));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start.Columns, MaxSize, nameof(start));
        ArgumentOutOfRangeException.ThrowIfLessThan(start.Rows, 1, nameof(start));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start.Rows, MaxSize, nameof(start));
        if (!options.Commands.TryGetValue(start.Agent, out var command) || command.Count == 0)
        {
            throw new InvalidOperationException($"No command is configured to start {start.Agent}.");
        }

        if (start.Resume is { } session)
        {
            if (!options.ResumeArguments.TryGetValue(start.Agent, out var resumeArguments))
            {
                throw new InvalidOperationException($"No resume is configured for {start.Agent}.");
            }

            command = [.. command, .. resumeArguments, session];
        }

        // The session the terminal runs: the one resumed, or one Switchboard chooses where the agent takes an id.
        var sessionId = start.Resume;
        if (sessionId is null && options.NewSessionArguments.TryGetValue(start.Agent, out var newSessionArguments))
        {
            sessionId = Guid.NewGuid().ToString("D");
            command = [.. command, .. newSessionArguments, sessionId];
        }

        if (start.FirstMessage is { } message)
        {
            // Last, as the agent's prompt; tmux runs a longer command without a shell, and reads a final ";" as a separator.
            command = [.. command, Literal(message)];
        }

        await ServerRunsAsync(cancellationToken); // Refuses a server Switchboard did not create.
        // A chosen id already in use is refused before tmux is asked, so a failed start never ends the terminal holding it.
        if (start.Id is { } taken && (await ListAsync(cancellationToken)).Any(terminal => terminal.Id == taken))
        {
            throw new TmuxException("A terminal with this id is already running.");
        }
        var id = start.Id ?? Guid.NewGuid().ToString("D");
        var target = $"={id}:";
        // One tmux call, so the session records its agent before an agent that ends at once could close it. The ";" arguments separate the tmux commands.
        // The mouse wheel scrolls back through a long history (Simon, 2026-12-10); set before the session, as a pane
        // takes the history limit it is created with.
        string[] arguments =
        [
            "set-option", "-g", "history-limit", "50000", ";",
            "set-option", "-g", "mouse", "on", ";",
            "new-session", "-d", "-s", id, "-c", Literal(start.ProjectDirectory),
            "-x", Number(start.Columns), "-y", Number(start.Rows), "--", .. command, ";",
            "set-option", "-g", ServerOption, "1", ";",
            "set-option", "-t", target, AgentOption, start.Agent.ToString(),
            .. sessionId is null ? Array.Empty<string>() : [";", "set-option", "-t", target, SessionOption, sessionId],
        ];
        // Once tmux is asked, the start is finished rather than abandoned, so a cancelled request never leaves an
        // agent running that its caller believes did not start.
        cancellationToken.ThrowIfCancellationRequested();
        TmuxResult result;
        try
        {
            result = await RunAsync(arguments, CancellationToken.None);
        }
        catch (TerminalHostException)
        {
            // tmux may have made the session before it stopped answering: reported as failed, so the agent is ended.
            await EndQuietlyAsync(id);
            throw;
        }

        // The id was taken after the check: the session under it is another start's, so it is never ended here.
        if (result.ExitCode != 0 && result.Error.Contains("duplicate session", StringComparison.Ordinal))
        {
            throw Failure("new-session", result);
        }

        // The terminal closes when its agent ends (Simon, issue #24), so an agent that could not run is already gone,
        // whether tmux finished the start or not. tmux then fails only because the session it was setting up is gone.
        OwnedTerminal? started;
        try
        {
            started = (await ListAsync(CancellationToken.None)).SingleOrDefault(terminal => terminal.Id == id);
        }
        catch (TerminalHostException)
        {
            // Reported as failed, so an agent it may have started is ended rather than left running unseen.
            await EndQuietlyAsync(id);
            throw;
        }

        var agentEnded = started is null && (result.ExitCode == 0 || result.Error.Contains("can't find session", StringComparison.Ordinal));
        if (agentEnded)
        {
            throw new TmuxException("The agent ended as soon as it started. Check that it runs in a normal terminal.");
        }

        if (result.ExitCode != 0)
        {
            // Any other error is a failed start, so an agent it may have left running is ended rather than kept.
            await EndQuietlyAsync(id);
            throw Failure("new-session", result);
        }

        return started!;
    }

    public async Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken)
    {
        if (!await ServerRunsAsync(cancellationToken))
        {
            return [];
        }

        var result = await RunAsync(["list-sessions", "-F", ListFormat], cancellationToken);
        if (result.ExitCode != 0)
        {
            return NoServer(result) ? [] : throw Failure("list-sessions", result); // It may have just ended.
        }

        var listed = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse).OfType<Listed>().ToList();
        foreach (var ended in listed.Where(terminal => terminal.AgentEnded))
        {
            // A terminal an earlier version kept open after its agent ended: closed now, as every terminal is (#24).
            await RunAsync(["kill-session", "-t", $"={ended.Terminal.Id}"], CancellationToken.None);
        }

        return [.. listed.Where(terminal => !terminal.AgentEnded).Select(terminal => terminal.Terminal)];
    }

    /// <summary>
    /// The text the terminal shows now (ADR-0008), its long lines joined again (`-J`), so a question wrapped by a narrow
    /// terminal reads whole. Only a terminal on Switchboard's own tmux server; null when there is none with that id.
    /// </summary>
    public async Task<string?> ScreenAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(id, "D", out _))
        {
            return null;
        }

        var result = await RunAsync(["capture-pane", "-p", "-J", "-t", $"={id}:"], cancellationToken);
        return result.ExitCode == 0 ? result.Output : null;
    }

    /// <summary>
    /// Types the line as literal keys (send-keys -l, after --, so tmux reads no option, key name or format in it), then
    /// Enter (#171, ADR-0011). Only into a terminal on Switchboard's own tmux server; false when there is none with that id.
    /// </summary>
    public async Task<bool> TypeLineAsync(string id, string line, CancellationToken cancellationToken)
    {
        if (line.Length == 0 || line.Any(char.IsControl))
        {
            throw new ArgumentException("A line is typed without control characters.", nameof(line));
        }

        if (!Guid.TryParseExact(id, "D", out _) || !(await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id))
        {
            return false;
        }

        var typed = await RunAsync(["send-keys", "-t", $"={id}:", "-l", "--", line], cancellationToken);
        if (typed.ExitCode != 0)
        {
            return (await ListAsync(CancellationToken.None)).Any(terminal => terminal.Id == id) ? throw Failure("send-keys", typed) : false;
        }

        var entered = await RunAsync(["send-keys", "-t", $"={id}:", "Enter"], cancellationToken);
        return entered.ExitCode == 0 || ((await ListAsync(CancellationToken.None)).Any(terminal => terminal.Id == id) ? throw Failure("send-keys", entered) : false);
    }

    public async Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken)
    {
        // A session id only, so nothing else is written into tmux.
        if (!Guid.TryParseExact(sessionId, "D", out _))
        {
            throw new ArgumentException("A session is recorded by its id.", nameof(sessionId));
        }

        if (!Guid.TryParseExact(id, "D", out _) || !(await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id))
        {
            return false;
        }

        var result = await RunAsync(["set-option", "-t", $"={id}:", SessionOption, sessionId], cancellationToken);
        if (result.ExitCode == 0)
        {
            return true;
        }

        // It may have ended since the check above. Only a read, so it stops with the request.
        return (await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id) ? throw Failure("set-option", result) : false;
    }

    public async Task<bool> StopAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(id, "D", out _) || !(await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id))
        {
            return false;
        }

        // As with a start: once tmux is asked, the stop is finished, so a cancelled request never reports a stop that
        // still happened as not done.
        cancellationToken.ThrowIfCancellationRequested();
        var result = await RunAsync(["kill-session", "-t", $"={id}"], CancellationToken.None);
        if (result.ExitCode == 0)
        {
            return true;
        }

        // It may have ended since the check above, for example through a second stop request.
        return (await ListAsync(CancellationToken.None)).Any(terminal => terminal.Id == id) ? throw Failure("kill-session", result) : false;
    }

    /// <summary>
    /// False when no server runs on the socket. Throws for a server Switchboard did not create, because it may run
    /// with other settings, such as Simon's ~/.tmux.conf.
    /// </summary>
    private async Task<bool> ServerRunsAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(["show-option", "-gqv", ServerOption], cancellationToken);
        if (result.ExitCode != 0)
        {
            return NoServer(result) ? false : throw Failure("show-option", result);
        }

        return result.Output.Trim() == "1"
            ? true
            : throw new TmuxException(
                $"The tmux server on socket '{options.Socket}' was not started by Switchboard, so it may use other settings. "
                + $"Stop it with `tmux -L {options.Socket} kill-server` (this ends its sessions), then try again.");
    }

    /// <summary>
    /// Before the first agent starts, or after the last one ends, there is no server: tmux says so, finds no socket
    /// (3.8), or sees the server exit while it asks. Any other error, such as a socket Switchboard may not open, is
    /// not "no server".
    /// </summary>
    private static bool NoServer(TmuxResult result) =>
        result.Error.Contains("no server running", StringComparison.Ordinal)
        || result.Error.Contains("server exited unexpectedly", StringComparison.Ordinal)
        || (result.Error.Contains("error connecting to", StringComparison.Ordinal)
            && result.Error.Contains("(No such file or directory)", StringComparison.Ordinal));

    private sealed record Listed(OwnedTerminal Terminal, bool AgentEnded);

    /// <summary>One line of <see cref="ListFormat"/>, or null for a session Switchboard did not start.</summary>
    private static Listed? Parse(string line)
    {
        var fields = line.Split(Separator, 6); // The folder comes last, so a tab in it stays in it.
        if (fields.Length != 6)
        {
            return null;
        }

        var agent = Enum.GetValues<AgentKind>().Cast<AgentKind?>().FirstOrDefault(kind => kind.ToString() == fields[1]);
        return agent is { } kind
            ? new Listed(
                new OwnedTerminal(
                    fields[0],
                    kind,
                    fields[5],
                    DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2], CultureInfo.InvariantCulture)),
                    fields[4] is { Length: > 0 } session ? session : null),
                AgentEnded: fields[3] == "1")
            : null;
    }

    public async Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(id, "D", out _) || !(await ListAsync(cancellationToken)).Any(terminal => terminal.Id == id))
        {
            return null;
        }

        try
        {
            return await TmuxTerminalConnection.OpenAsync(StartInfo(["-C", "attach-session", "-t", $"={id}"]), id, cancellationToken);
        }
        catch (TmuxException)
        {
            if ((await ListAsync(CancellationToken.None)).Any(terminal => terminal.Id == id))
            {
                throw;
            }

            return null; // It ended since the check above, for example because it was stopped.
        }
    }

    /// <summary>A tmux client on Switchboard's socket; every value is its own argument.</summary>
    private ProcessStartInfo StartInfo(IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(options.Executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // -f /dev/null: a server Switchboard creates ignores ~/.tmux.conf (a server it did not create is refused).
        foreach (var argument in (string[])["-L", options.Socket, "-f", "/dev/null", .. arguments])
        {
            info.ArgumentList.Add(argument);
        }

        return info;
    }

    private async Task<TmuxResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var info = StartInfo(arguments);
        cancellationToken.ThrowIfCancellationRequested(); // A cancelled call never starts tmux.
        Process? started;
        try
        {
            started = Process.Start(info);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new TmuxException($"tmux could not be run ({options.Executable}): {error.Message}. Check that tmux is installed.");
        }

        using var process = started ?? throw new TmuxException($"{options.Executable} did not start.");
        // Even a call run without the caller's token (start, stop) ends when tmux hangs, so a request never waits forever.
        using var timeout = new CancellationTokenSource(options.Timeout);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ending.Token);
            var error = process.StandardError.ReadToEndAsync(ending.Token);
            await process.WaitForExitAsync(ending.Token);
            return new TmuxResult(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            throw new TmuxException(string.Create(CultureInfo.InvariantCulture, $"tmux did not answer within {options.Timeout.TotalSeconds:0.#} s."));
        }
        catch (OperationCanceledException)
        {
            // A cancelled call ends its tmux process rather than leaving it running. Commands that change state are
            // run without a token once asked (start, stop), so this only ends reads.
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>Ends the session of a start reported as failed. Best effort: a kill that fails too never hides why the start failed.</summary>
    private async Task EndQuietlyAsync(string id)
    {
        try
        {
            await RunAsync(["kill-session", "-t", $"={id}"], CancellationToken.None);
        }
        catch (TerminalHostException)
        {
            // The start's own failure is what the caller is told.
        }
    }

    private static TmuxException Failure(string command, TmuxResult result) =>
        new($"tmux {command} failed with exit code {result.ExitCode}: {result.Error.Trim()}");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The text as one literal tmux argument. tmux reads an argument that ends in ";" as the end of its command, and
    /// "\;" as a ";" kept in the text, so a final ";" gets a backslash (security review of the watch slice, issue #37).
    /// </summary>
    private static string Literal(string text) => text.EndsWith(';') ? $"{text[..^1]}\\;" : text;

    private sealed record TmuxResult(int ExitCode, string Output, string Error);
}
