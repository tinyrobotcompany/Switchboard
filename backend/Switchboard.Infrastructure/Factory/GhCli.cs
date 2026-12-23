using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Factory;

/// <summary>How the factory board runs <c>gh</c> (ADR-0016, FB20 to FB22).</summary>
public sealed class GhOptions
{
    public const string Section = "Switchboard:GitHub";

    /// <summary>False turns reading GitHub off (FB22).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary><c>gh</c>, found on the PATH the way tmux is; tests point it at a fake.</summary>
    public string Executable { get; set; } = "gh";

    public int TimeoutMilliseconds { get; set; } = 10_000;

    public const int MaxOutputBytes = 1024 * 1024;
}

/// <summary>Why a read failed (FB21).</summary>
public enum GhFailure { NotInstalled, NotLoggedIn, RepositoryNotFound, TimedOut, Unreadable }

/// <summary>What the two commands returned, or why they failed.</summary>
public sealed record GhBoardRead(string? IssuesJson, string? PullRequestsJson, GhFailure? Failure);

/// <summary>
/// Runs the factory board's two fixed, read-only <c>gh</c> commands (ADR-0016, FB20): arguments as a list, an explicit
/// <c>--repo</c>, in Switchboard's state folder, with no prompt, pager, colour or update check, at most 10 seconds and
/// 1 MiB each. The caller has checked the repository name (FB19).
/// </summary>
public sealed class GhCli(GhOptions options, string workingDirectory)
{
    private const string RepoPlaceholder = "{repo}";

    /// <summary>The only commands it runs; <c>{repo}</c> is replaced by the checked repository.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Commands { get; } =
    [
        ["issue", "list", "--repo", RepoPlaceholder, "--state", "open", "--limit", "200", "--json", "number,title,labels,body,url"],
        ["pr", "list", "--repo", RepoPlaceholder, "--state", "open", "--limit", "200", "--json", "number,isDraft,closingIssuesReferences,url"],
    ];

    public async Task<GhBoardRead> ReadBoardAsync(string repository, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.TimeoutMilliseconds);
        var runs = Commands.Select(command => RunAsync([.. command.Select(part => part == RepoPlaceholder ? repository : part)], timeout)).ToArray();
        var results = await Task.WhenAll(runs).ConfigureAwait(false);
        var failure = results.Select(result => result.Failure).OfType<GhFailure>().OrderBy(kind => kind).Cast<GhFailure?>().FirstOrDefault();
        return failure is not null ? new GhBoardRead(null, null, failure) : new GhBoardRead(results[0].Output, results[1].Output, null);
    }

    /// <summary>The only variables gh gets from Switchboard's own environment (FB31): where to find programs and the login.</summary>
    /// On Linux gh keeps its token in the system keyring (reached over D-Bus) and its config under XDG_CONFIG_HOME.
    private static readonly string[] Allowed =
        ["PATH", "HOME", "USER", "LOGNAME", "TMPDIR", "LANG", "LC_ALL", "XDG_CONFIG_HOME", "XDG_RUNTIME_DIR", "DBUS_SESSION_BUS_ADDRESS"];

    private sealed record Run(string? Output, GhFailure? Failure);

    private async Task<Run> RunAsync(IReadOnlyList<string> arguments, CancellationTokenSource timeout)
    {
        var start = new ProcessStartInfo(options.Executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        // FB31: an allow-list. Nothing else from the shell reaches gh: no host, token, config folder, proxy or debug
        // setting, so it uses Simon's own login on github.com and its answer keeps its plain shape.
        var allowed = Allowed.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        start.Environment.Clear();
        foreach (var (name, value) in allowed)
        {
            if (value is not null) start.Environment[name] = value;
        }

        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        start.Environment["GH_PAGER"] = "";
        start.Environment["NO_COLOR"] = "1";

        // git, should gh ever start it, finds no repository even if the state folder sits inside one.
        var folder = Path.GetFullPath(workingDirectory);
        start.Environment["GIT_DIR"] = Path.Combine(folder, ".no-git");
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar)) ?? folder;

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return new Run(null, GhFailure.NotInstalled);
        }

        using (process)
        {
            process.StandardInput.Close();
            var output = ReadCappedAsync(process.StandardOutput.BaseStream, GhOptions.MaxOutputBytes, timeout.Token);
            var error = ReadCappedAsync(process.StandardError.BaseStream, 64 * 1024, timeout.Token, keepDraining: true);
            try
            {
                // Output first: a process still writing past the limit is ended, not waited for.
                var (text, overflow) = await output.ConfigureAwait(false);
                if (overflow)
                {
                    End(process);
                    return new Run(null, GhFailure.Unreadable);
                }

                var (errorText, _) = await error.ConfigureAwait(false);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                if (process.ExitCode == 0) return new Run(text, null);
                return new Run(null, Classify(process.ExitCode, errorText));
            }
            catch (OperationCanceledException)
            {
                End(process);
                return new Run(null, GhFailure.TimedOut);
            }
            catch (IOException)
            {
                End(process);
                return new Run(null, GhFailure.Unreadable);
            }
        }
    }

    private static GhFailure Classify(int exitCode, string error) =>
        exitCode == 4 || error.Contains("gh auth login", StringComparison.Ordinal) ? GhFailure.NotLoggedIn
        : error.Contains("Could not resolve to a Repository", StringComparison.Ordinal) ? GhFailure.RepositoryNotFound
        : GhFailure.Unreadable;

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // It ended on its own meanwhile.
        }
    }

    /// <summary>Reads up to <paramref name="limit"/> bytes; more than that is an overflow, and reading stops.</summary>
    /// <summary>
    /// Reads a stream up to <paramref name="limit"/> bytes. Past it, the output stops there (Overflow); with
    /// <paramref name="keepDraining"/> the rest is read and dropped, so a process writing a lot of errors never blocks.
    /// </summary>
    private static async Task<(string Text, bool Overflow)> ReadCappedAsync(Stream stream, int limit, CancellationToken cancellationToken, bool keepDraining = false)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        var overflow = false;
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (overflow) continue;
            if (buffer.Length + read > limit)
            {
                if (!keepDraining) return ("", true);
                overflow = true;
                buffer.Write(chunk, 0, (int)(limit - buffer.Length));
                continue;
            }

            buffer.Write(chunk, 0, read);
        }

        if (overflow) return (Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), true);

        return (Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), false);
    }
}

/// <summary>A folder's GitHub repository, read from Git's own files, never by running <c>git</c> (FB26).</summary>
public sealed class GitHubRepositoryOf(GitLocator locator)
{
    private const long MaxConfigBytes = 64 * 1024;

    /// <summary>The main checkout of the repository <paramref name="folder"/> is in, never a worktree (FR4); null outside Git.</summary>
    public string? MainCheckout(string folder) => locator.Locate(folder)?.Repository is { } main && Directory.Exists(main) ? main : null;

    public string? Find(string folder)
    {
        var location = locator.Locate(folder);
        if (location is null) return null;
        var config = Path.Combine(location.Repository, ".git", "config");
        try
        {
            var file = new FileInfo(config);
            if (!file.Exists || file.Length > MaxConfigBytes) return null;
            return Domain.Factory.GitHubRemote.RepositoryOf(File.ReadAllText(config));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
