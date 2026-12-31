using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Factory;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Factory;

namespace Switchboard.Api.Factory;

/// <summary>
/// <c>POST /api/factory/runs</c> (docs/rules/FR-factory-run.md, #227): Simon starts one Claude Code Agent in Chief for a
/// ready issue, in a Switchboard-owned terminal in the repository's main checkout. At most two runs go at once, and a
/// run ends when its terminal ends. The guard has already checked Host, Origin and the session cookie (ADR-0004).
/// </summary>
public static partial class FactoryEndpoints
{
    private const int MaxRunBodyBytes = 4 * 1024; // FR1
    private const int MaxIssue = 999_999_999; // FR2
    internal const int MaxRuns = 2; // FR5, ADR-0017
    private const int RunColumns = 120;
    private const int RunRows = 40;
    private const string RunUnreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static async Task<IResult> StartRunAsync(
        HttpRequest request, GhCli gh, IOptions<GhOptions> options, ITerminalHost terminals, PlanCatalog plans, SessionCatalog sessions,
        GitHubRepositoryOf repositories, IOptions<LocalServerOptions> local, RunStartLock starting, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return Refuse(StatusCodes.Status501NotImplemented, "Runs start on macOS and Linux only."); // Private files need Unix modes.
        }

        var (repository, issue, refusal) = await ReadRunRequestAsync(request, cancellationToken); // FR1 FR2
        if (refusal is not null)
        {
            return refusal;
        }

        if (RunFolder(repository!, plans, sessions, repositories) is not { } folder) // FR4
        {
            return Refuse(StatusCodes.Status409Conflict, $"Switchboard knows no folder of {repository}. Start a plan or an agent in it first.");
        }

        var runsFolder = RunsFolder(local.Value.StateDirectory);
        // FR6: a request the page gave up on while it waited its turn does nothing. The board is read and the runs
        // counted only once it has its turn, so a start never acts on an older view.
        await starting.Gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (board, unavailable) = await BoardAsync(repository!, gh, options.Value, cancellationToken); // FR3
            if (board is null)
            {
                return unavailable!;
            }

            if (board.Truncated) // FB17: an issue past the first 200, or a pull request closing it, would go unseen.
            {
                return Refuse(StatusCodes.Status409Conflict,
                    $"{repository} has more than 200 open issues or pull requests, so Switchboard cannot tell whether #{issue} is ready.");
            }

            var item = board.Items.FirstOrDefault(candidate => candidate.Number == issue);
            if (item is null)
            {
                return Refuse(StatusCodes.Status409Conflict, $"#{issue} is not an open issue of {repository}.");
            }

            if (item.Status != IssueStatus.Ready)
            {
                return Refuse(StatusCodes.Status409Conflict, $"#{issue} is not ready: {item.Reason}.");
            }

            // FR16: an issue a batch holds is started by its batch, never on its own; an unreadable record may hold it.
            var batches = BatchStarter.Records(local.Value.StateDirectory);
            if (batches.Any(batch => batch.Record is null))
            {
                return Refuse(StatusCodes.Status409Conflict, $"A batch cannot be read, so #{issue} cannot be started now.");
            }

            if (batches.Any(batch => batch.Record is { } record
                && string.Equals((string?)record["repository"], repository, StringComparison.OrdinalIgnoreCase)
                && BatchStarter.Held(local.Value.StateDirectory, batch).Contains(issue)))
            {
                return Refuse(StatusCodes.Status409Conflict, $"#{issue} is waiting in a batch.");
            }

            IReadOnlySet<string> listed;
            try
            {
                listed = await ListedAsync(terminals, cancellationToken);
            }
            catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
            {
                return Refuse(StatusCodes.Status500InternalServerError, $"The Agent in Chief could not be started: {error.Message}");
            }

            List<RunRecords.Run> going;
            try
            {
                going = RunRecords.Going(runsFolder, listed, removeEnded: true); // FR9
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Refuse(StatusCodes.Status500InternalServerError, $"The Agent in Chief could not be started: {error.Message}");
            }

            if (going.Any(run => run.Issue == issue && string.Equals(run.Repository, repository, StringComparison.OrdinalIgnoreCase)))
            {
                return Refuse(StatusCodes.Status409Conflict, $"#{issue} already has an Agent in Chief. Look in Sessions.");
            }

            if (going.Count >= MaxRuns)
            {
                return Refuse(StatusCodes.Status409Conflict, "Two Agent in Chief runs are going. Start this one when one of them ends.");
            }

            return await StartAgentInChiefAsync(terminals, runsFolder, folder, repository!, issue);
        }
        finally
        {
            starting.Gate.Release();
        }
    }

    /// <summary>FR7, FR8: writes the run record, then starts Claude Code with the fixed first message.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task<IResult> StartAgentInChiefAsync(ITerminalHost terminals, string runsFolder, string folder, string repository, int issue)
    {
        var terminal = Guid.NewGuid().ToString("D");
        return await StartTerminalAsync(terminals, runsFolder, folder, repository, issue, terminal) is { } failure
            ? Refuse(StatusCodes.Status500InternalServerError, failure)
            : TypedResults.Json(new { terminal }, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>FR7: the fixed first message: only the checked repository name and issue number, never anything Simon or GitHub wrote (DSP-02).</summary>
    internal static string FirstMessage(string repository, int issue) =>
        $"You are the Agent in Chief for issue #{issue} in {repository}. Read it with `gh issue view {issue} --repo {repository}`, "
        + "then this project's AGENTS.md and CLAUDE.md. Create your own branch and worktree first (branch-discipline). "
        + "Clarify the issue with Simon before you plan, show him your workflow plan with every agent prompt, and wait for his approval of each launch. Never merge.";

    /// <summary>
    /// FR7, FR8 (and BS9, BS12): writes the run record for <paramref name="terminal"/>, then starts Claude Code with the
    /// fixed first message. Null when it started; otherwise the sentence that says why not, with any terminal it may have
    /// started stopped (FR8's undo).
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    internal static async Task<string?> StartTerminalAsync(ITerminalHost terminals, string runsFolder, string folder, string repository, int issue, string terminal)
    {
        try
        {
            RunRecords.Write(runsFolder, repository, issue, terminal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"The Agent in Chief could not be started: {error.Message}";
        }

        try
        {
            // Once the record is written the start finishes or is undone, whatever the page does.
            await terminals.StartAsync(
                new TerminalStart(AgentKind.ClaudeCode, folder, RunColumns, RunRows, Id: terminal, FirstMessage: FirstMessage(repository, issue)), CancellationToken.None);
            return null;
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException or ArgumentException)
        {
            await UndoStartAsync(terminals, runsFolder, terminal);
            return $"The Agent in Chief could not be started: {error.Message}";
        }
    }

    /// <summary>
    /// FR8: tmux may have started the agent before it failed, so its terminal is stopped. The record goes only once the
    /// terminal is known to be gone; while it is listed, or the listing fails, it keeps its slot and FR9 removes it later.
    /// </summary>
    internal static async Task UndoStartAsync(ITerminalHost terminals, string runsFolder, string terminal)
    {
        try
        {
            await terminals.StopAsync(terminal, CancellationToken.None);
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException or ArgumentException)
        {
            // Best effort: whether it is gone is checked next.
        }

        try
        {
            if (!(await ListedAsync(terminals, CancellationToken.None)).Contains(terminal))
            {
                RunRecords.Remove(runsFolder, terminal);
            }
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
        {
            // Not known to be gone: the record stays until a listing shows it is.
        }
    }

    /// <summary>FR11: a going run of the repository, as the board names it.</summary>
    private sealed record BoardRun(int Issue, string Terminal);

    /// <summary>
    /// FR11: the issues of <paramref name="repository"/> with a going run, each with its terminal. Ended runs are removed
    /// only when no start is under way, since a start's record is written before its terminal is listed. A failed
    /// listing names none.
    /// </summary>
    private static async Task<BoardRun[]> GoingRunsAsync(string repository, ITerminalHost terminals, string stateDirectory, RunStartLock starting, CancellationToken cancellationToken)
    {
        // The lock first, then the listing: a start that finished before the listing is in it, so its record is never
        // taken for an ended run.
        var mayRemove = await starting.Gate.WaitAsync(0, CancellationToken.None);
        try
        {
            var listed = await ListedAsync(terminals, cancellationToken);
            return [.. RunRecords.Going(RunsFolder(stateDirectory), listed, removeEnded: mayRemove)
                .Where(run => run.Issue is not null && string.Equals(run.Repository, repository, StringComparison.OrdinalIgnoreCase))
                .GroupBy(run => run.Issue!.Value)
                .OrderBy(runs => runs.Key)
                .Select(runs => new BoardRun(runs.Key, runs.Select(run => run.Terminal).Order(StringComparer.Ordinal).First()))];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TerminalHostException or InvalidOperationException)
        {
            return []; // FR11: the board is still shown.
        }
        finally
        {
            if (mayRemove) starting.Gate.Release();
        }
    }

    internal static async Task<IReadOnlySet<string>> ListedAsync(ITerminalHost terminals, CancellationToken cancellationToken) =>
        (await terminals.ListAsync(cancellationToken)).Select(listed => listed.Id).ToHashSet(StringComparer.Ordinal);

    internal static string RunsFolder(string stateDirectory) => Path.Combine(stateDirectory, "factory", "runs");

    /// <summary>FR1, FR2: the repository and issue, checked; or the refusal to answer with.</summary>
    private static async Task<(string? Repository, int Issue, IResult? Refusal)> ReadRunRequestAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var bytes = await ReadCappedBodyAsync(request, cancellationToken);
        if (bytes is null)
        {
            return (null, 0, Refuse(StatusCodes.Status400BadRequest, RunUnreadable));
        }

        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("repo", out var repo) || !root.TryGetProperty("issue", out var number))
            {
                return (null, 0, Refuse(StatusCodes.Status400BadRequest, RunUnreadable));
            }

            var repository = repo.ValueKind == JsonValueKind.String ? repo.GetString() : null;
            if (!RepositoryName.IsValid(repository))
            {
                return (null, 0, Refuse(StatusCodes.Status400BadRequest, BadName));
            }

            if (number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var issue) || issue < 1 || issue > MaxIssue)
            {
                return (null, 0, Refuse(StatusCodes.Status400BadRequest, "Name the issue by its number."));
            }

            return (repository, issue, null);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return (null, 0, Refuse(StatusCodes.Status400BadRequest, RunUnreadable)); // Not JSON, or a lone surrogate.
        }
    }

    private static async Task<byte[]?> ReadCappedBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxRunBodyBytes)
        {
            return null;
        }

        var buffer = new byte[MaxRunBodyBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        return length > MaxRunBodyBytes ? null : buffer[..length];
    }

    private static IResult Refuse(int status, string message) => Results.Json(new { message }, statusCode: status);

    /// <summary>
    /// The run records (FR8, FR9): <c>&lt;state&gt;/factory/runs/&lt;terminal id&gt;.json</c>, private to Simon. Only files
    /// named by a terminal id are records; anything else in the folder is left alone.
    /// </summary>
    internal static class RunRecords
    {
        private const long MaxRecordBytes = 64 * 1024;

        /// <summary>A going run; <see cref="Repository"/> and <see cref="Issue"/> are null for a record that cannot be read.</summary>
        public sealed record Run(string Terminal, string? Repository, int? Issue);

        /// <exception cref="IOException">The folder cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder cannot be read.</exception>
        public static List<Run> Going(string folder, IReadOnlySet<string> listed, bool removeEnded)
        {
            var going = new List<Run>();
            if (!Directory.Exists(folder))
            {
                return going;
            }

            var batchesRead = false;
            IReadOnlySet<string>? starting = null; // BS10: null when a batch record cannot be read, so nothing is removed.
            // A snapshot first: removing entries while the folder is still being read could skip a going record.
            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                var terminal = Path.GetFileNameWithoutExtension(file);
                if (!Guid.TryParseExact(terminal, "D", out _) || !string.Equals(terminal, terminal.ToLowerInvariant(), StringComparison.Ordinal))
                {
                    continue;
                }

                if (listed.Contains(terminal))
                {
                    going.Add(Read(file, terminal));
                }
                else if (removeEnded && Removable(terminal))
                {
                    Remove(folder, terminal); // FR9: its terminal is gone, so the run has ended.
                }
            }

            return going;

            bool Removable(string terminal)
            {
                if (!batchesRead)
                {
                    starting = BatchStarter.StartingTerminals(Path.Combine(Path.GetDirectoryName(folder)!, "batches"));
                    batchesRead = true;
                }

                return starting is not null && !starting.Contains(terminal);
            }
        }

        private static Run Read(string file, string terminal)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length is 0 or > MaxRecordBytes)
                {
                    return new Run(terminal, null, null); // Of no size (empty, a pipe) is never opened, so reading never blocks.
                }

                using var document = JsonDocument.Parse(File.ReadAllBytes(file));
                var root = document.RootElement;
                return root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("schemaVersion", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var schema) && schema == 1
                    && root.TryGetProperty("repository", out var repository) && repository.ValueKind == JsonValueKind.String && RepositoryName.IsValid(repository.GetString())
                    && root.TryGetProperty("issue", out var issue) && issue.ValueKind == JsonValueKind.Number && issue.TryGetInt32(out var number) && number is >= 1 and <= MaxIssue
                    && root.TryGetProperty("terminal", out var named) && named.ValueKind == JsonValueKind.String && named.GetString() == terminal
                        ? new Run(terminal, repository.GetString(), number)
                        : new Run(terminal, null, null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                return new Run(terminal, null, null); // FR9: still a going run while its terminal is listed.
            }
        }

        [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
        public static void Write(string folder, string repository, int issue, string terminal)
        {
            foreach (var made in new[] { Path.GetDirectoryName(folder)!, folder })
            {
                Directory.CreateDirectory(made, OwnerOnlyFolder);
                File.SetUnixFileMode(made, OwnerOnlyFolder); // Also when it was already there (FR8).
            }
            var body = new
            {
                schemaVersion = 1,
                repository,
                issue,
                terminal,
                startedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            };
            using var stream = new FileStream(Path.Combine(folder, terminal + ".json"), new FileStreamOptions
            {
                Mode = FileMode.CreateNew, // Never overwritten.
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            });
            stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body)));
        }

        public static void Remove(string folder, string terminal)
        {
            try
            {
                File.Delete(Path.Combine(folder, terminal + ".json"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Best effort: the next start or board read tries again.
            }
        }
    }
}
