using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Factory;
using Switchboard.Infrastructure.Factory;

namespace Switchboard.Api.Factory;

/// <summary>How often the batch starter runs (BS6): <c>Switchboard:Factory:Batches</c>.</summary>
public sealed class BatchStarterOptions
{
    public const string Section = "Switchboard:Factory:Batches";

    /// <summary>The time between two rounds.</summary>
    public int EveryMilliseconds { get; set; } = 10_000;

    /// <summary>The time from Switchboard's start to its first round.</summary>
    public int FirstMilliseconds { get; set; } = 2_000;
}

/// <summary>
/// The batch starter (docs/rules/BS-batch-starter.md, ADR-0018, #244): starts the issues Simon approved in a batch at A6,
/// in his order, whenever fewer than 2 runs are going. Nothing is kept in memory to be written later; when in doubt it
/// waits.
/// </summary>
public sealed partial class BatchStarter(
    GhCli gh, IOptions<GhOptions> ghOptions, ITerminalHost terminals, PlanCatalog plans, SessionCatalog sessions,
    GitHubRepositoryOf repositories, IOptions<LocalServerOptions> local, RunStartLock starting, TimeProvider clock,
    ILogger<BatchStarter> logger)
{
    private const long MaxRecordBytes = 64 * 1024; // BS3
    private const int MaxIssues = 20; // BS2
    private const int MaxIssue = 999_999_999; // FR2
    private const int FailedReadsToPause = 5; // BS13
    private const int MaxReason = 500; // BS4
    private static readonly TimeSpan Watch = TimeSpan.FromSeconds(60); // BS12
    private static readonly TimeSpan ReadAgainAfter = TimeSpan.FromSeconds(60); // BS13
    private const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly string[] States = ["waiting", "starting", "started", "skipped", "failed", "removed"];
    private static readonly string[] RecordFields = ["schemaVersion", "name", "plan", "repository", "approvedAt", "paused", "issues"];
    private static readonly string[] EntryFields = ["issue", "state", "at", "reason", "terminal"];
    private static readonly string[] PauseFields = ["at", "reason"];
    private const string DidNotStart = "Its Agent in Chief did not start, or ended at once.";
    private const string EndedEarly = "Its Agent in Chief ended within a minute.";

    private readonly SemaphoreSlim rounds = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> ownStarts = new(StringComparer.Ordinal); // BS12: terminal, started at
    private readonly Dictionary<string, (int Failures, DateTimeOffset ReadAgainAt)> reads = new(StringComparer.Ordinal); // BS13
    private readonly HashSet<string> reported = new(StringComparer.Ordinal); // BS3

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}-A6-r[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex RecordName();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanId();

    private string StateDirectory => local.Value.StateDirectory;

    private string Folder => Path.Combine(StateDirectory, "factory", "batches");

    private string RunsFolder => FactoryEndpoints.RunsFolder(StateDirectory);

    /// <summary>A record as read: its name and path, and its content, or null when it is refused (BS3).</summary>
    /// <summary>A record, or null when refused (BS3); Approved while its A6 reply is there (BS19).</summary>
    internal sealed record Batch(string Name, string Path, JsonObject? Record, bool Approved = true);

    private enum Outcome { Done, Full }

    /// <summary>One round (BS6 to BS14). It never throws (BS18).</summary>
    public async Task RunRoundAsync(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // BS18, as FR: private files need Unix modes.
        }

        await rounds.WaitAsync(cancellationToken);
        try
        {
            using var held = TakeRoundLock(); // BS17
            if (held is null)
            {
                return;
            }

            await RoundAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Switchboard is stopping.
        }
        catch (Exception error)
        {
            logger.LogWarning("A round of the batch starter failed: {Kind}", error.GetType().Name); // BS18: no values.
        }
        finally
        {
            rounds.Release();
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private async Task RoundAsync(CancellationToken cancellationToken)
    {
        var batches = Scan();
        var now = clock.GetUtcNow();
        var unfinished = batches.Where(batch => batch.Record is { } record && !Finished(record, now)).ToList();
        if (unfinished.Count == 0)
        {
            return; // BS6: no tmux process, no GitHub read.
        }

        IReadOnlySet<string> listed;
        try
        {
            listed = await FactoryEndpoints.ListedAsync(terminals, cancellationToken);
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
        {
            return; // BS6: a round whose listing fails changes nothing.
        }

        var settled = new List<Batch>();
        foreach (var batch in unfinished)
        {
            if (await ForBatchAsync(() => SettleAsync(batch, listed, cancellationToken)))
            {
                settled.Add(batch); // BS4: a settling that was not saved leaves nothing more to do for the batch this round.
            }
        }

        if (batches.Any(batch => batch.Record is null))
        {
            return; // BS3: a refused record may hold issues that already started.
        }

        foreach (var batch in settled
            .Where(batch => batch.Approved) // BS19: nothing new starts from a record without its reply.
            .OrderBy(batch => Time(batch.Record!["approvedAt"]))
            .ThenBy(batch => batch.Name, StringComparer.Ordinal))
        {
            Outcome outcome = Outcome.Done;
            await ForBatchAsync(async () =>
            {
                outcome = await StartNextAsync(batch, cancellationToken);
                return true;
            });
            if (outcome == Outcome.Full)
            {
                return; // BS6: with 2 runs going, no start.
            }
        }
    }

    /// <summary>
    /// BS13: runs one batch's step; an error listing terminals or reading files ends that step only, so other batches are
    /// not held up. False when the step failed or said so.
    /// </summary>
    private static async Task<bool> ForBatchAsync(Func<Task<bool>> step)
    {
        try
        {
            return await step();
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>BS17: the round lock file, held for the round; null when another process holds it.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private FileStream? TakeRoundLock()
    {
        var factory = Path.Combine(StateDirectory, "factory");
        Directory.CreateDirectory(factory, OwnerOnlyFolder);
        try
        {
            return new FileStream(Path.Combine(factory, "batches.lock"), new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                UnixCreateMode = OwnerOnlyFile,
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>BS15: the plain files named as records; each read, or refused (BS3).</summary>
    private List<Batch> Scan()
    {
        var found = Records(StateDirectory);
        foreach (var batch in found.Where(batch => batch.Record is null))
        {
            if (reported.Add(batch.Name + ".json"))
            {
                logger.LogWarning("The batch record {File} is refused, so no batch starts anything until it is fixed.", batch.Name + ".json"); // BS3
            }
        }

        return found;
    }

    /// <summary>
    /// BS15: every batch record of <paramref name="stateDirectory"/>, each read or refused (null, BS3). Shared with the
    /// A6 approval (BA17) and the batch read (BA20), so all three read records the same way.
    /// </summary>
    internal static List<Batch> Records(string stateDirectory)
    {
        var folder = System.IO.Path.Combine(stateDirectory, "factory", "batches");
        try
        {
            return Directory.Exists(folder) ? ReadAll(stateDirectory, folder) : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed may hold any record, so it counts as one refused record (BS3): nothing
            // starts, and every reader says it cannot read the batches rather than failing.
            return [new Batch(UnreadableFolder, folder, null)];
        }
    }

    /// <summary>The name <see cref="Records"/> gives the batches folder itself when it cannot be listed.</summary>
    internal const string UnreadableFolder = "";

    private static List<Batch> ReadAll(string stateDirectory, string folder)
    {
        var found = new List<Batch>();
        foreach (var path in Directory.GetFileSystemEntries(folder))
        {
            var file = System.IO.Path.GetFileName(path);
            if (!file.EndsWith(".json", StringComparison.Ordinal) || !RecordName().IsMatch(file[..^5]))
            {
                continue;
            }

            var info = new FileInfo(path);
            if (info.LinkTarget is not null || (info.Attributes & FileAttributes.Directory) != 0)
            {
                continue; // BS15: a link or a folder is not a record.
            }

            var name = file[..^5];
            var record = Read(path, name);
            found.Add(new Batch(name, path, record, record is null || Approved(stateDirectory, name, record))); // BS19
        }

        return found;
    }

    /// <summary>The issues of <paramref name="record"/> that are waiting or starting: what an unfinished batch holds (BA5, BA17).</summary>
    internal static IEnumerable<int> Held(JsonObject record) =>
        Entries(record).Where(entry => Text(entry["state"]) is "waiting" or "starting").Select(entry => Int(entry["issue"])!.Value);

    /// <summary>
    /// BA18, BA5, BA17: what <paramref name="batch"/> holds. A record still paused from saving whose reply was never written
    /// is what an interrupted approval left, so it holds nothing; with its reply, A6 is answered and it holds its issues.
    /// </summary>
    /// <summary>BS19: a record without its reply holds only the issues it is starting; its waiting issues are free.</summary>
    internal static IEnumerable<int> Held(string stateDirectory, Batch batch) => batch.Approved
        ? Held(batch.Record!)
        : Entries(batch.Record!).Where(entry => Text(entry["state"]) == "starting").Select(entry => Int(entry["issue"])!.Value);

    private const long MaxReplyBytes = 64 * 1024;

    /// <summary>
    /// BS19: true while the record's A6 reply is there, in the plan's replies/ or replies/done/, of kind approveBatch,
    /// for its plan and revision, with its issues in its order. Without it the record is not a batch.
    /// </summary>
    internal static bool Approved(string stateDirectory, string name, JsonObject record)
    {
        var at = name.LastIndexOf("-A6-r", StringComparison.Ordinal);
        var plan = name[..at];
        if (Text(record["plan"]) != plan || !long.TryParse(name[(at + "-A6-r".Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out var revision))
        {
            return false;
        }

        var issues = Entries(record).Select(entry => Int(entry["issue"])).ToArray();
        var plansFolder = System.IO.Path.Combine(stateDirectory, "plans");
        try
        {
            if (new DirectoryInfo(plansFolder).LinkTarget is not null || new DirectoryInfo(System.IO.Path.Combine(plansFolder, plan)).LinkTarget is not null)
            {
                return false; // BS19: never through a link.
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false; // One plan folder that cannot be read stops only its own batch.
        }

        var replies = System.IO.Path.Combine(plansFolder, plan, "replies");
        foreach (var path in new[] { System.IO.Path.Combine(replies, $"A6-r{revision}.json"), System.IO.Path.Combine(replies, "done", $"A6-r{revision}.json") })
        {
            try
            {
                var info = new FileInfo(path);
                // BS19: never through a link, and an empty file (a pipe) is never opened, so the read never blocks.
                if (!info.Exists || info.Length == 0 || info.Length > MaxReplyBytes || info.LinkTarget is not null || new DirectoryInfo(System.IO.Path.GetDirectoryName(path)!).LinkTarget is not null
                    || new DirectoryInfo(replies).LinkTarget is not null)
                {
                    continue;
                }

                if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject reply
                    && Text(reply["kind"]) == "approveBatch" && Text(reply["target"]) == "A6" && Text(reply["planId"]) == plan
                    && reply["revision"] is JsonValue value && value.TryGetValue<long>(out var replied) && replied == revision
                    && reply["issues"] is JsonArray chosen && chosen.Select(Int).SequenceEqual(issues))
                {
                    return true;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
            {
                // A reply that cannot be read does not count.
            }
        }

        return false;
    }

    /// <summary>BA18: takes away a record whose reply could not be written; best effort, since it is no batch without it (BS19).</summary>
    internal static void Remove(string stateDirectory, string name) =>
        Delete(System.IO.Path.Combine(stateDirectory, "factory", "batches", name + ".json"));

    /// <summary>
    /// BA18, BS1: writes <paramref name="record"/> whole, over any file of its name (which BS19 does not count, since no reply
    /// for it was found), private to Simon (folder 0700, file 0600), and never over 64 KiB (BS4).
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    internal static bool Replace(string stateDirectory, JsonObject record)
    {
        var folder = System.IO.Path.Combine(stateDirectory, "factory", "batches");
        var name = (string)record["name"]!;
        var path = System.IO.Path.Combine(folder, name + ".json");
        var bytes = Encoding.UTF8.GetBytes(record.ToJsonString());
        if (bytes.Length > MaxRecordBytes || !Valid(record, name))
        {
            return false;
        }

        var temporary = System.IO.Path.Combine(folder, $".{name}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(folder, OwnerOnlyFolder);
            File.SetUnixFileMode(folder, File.GetUnixFileMode(folder) & OwnerOnlyFolder);
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerOnlyFile }))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Delete(temporary);
            return false;
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort: a temporary name is never read as a record (BS15).
        }
    }

    /// <summary>BS2, BS3: the record, or null when it is refused.</summary>
    private static JsonObject? Read(string path, string name)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > MaxRecordBytes)
            {
                return null; // BS3, BS15: of no size (empty, a pipe, a device) is refused unopened, so reading never blocks.
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxRecordBytes)
            {
                return null;
            }

            return JsonNode.Parse(bytes) is JsonObject record && Valid(record, name) ? record : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static bool Valid(JsonObject record, string name)
    {
        if (!Exactly(record, RecordFields)
            || Int(record["schemaVersion"]) != 1
            || Text(record["name"]) != name
            || Text(record["plan"]) is not { } plan || !PlanId().IsMatch(plan) || !name.StartsWith(plan + "-A6-r", StringComparison.Ordinal)
            || !RecordName().IsMatch(name) || !name[(plan.Length + 5)..].All(char.IsAsciiDigit)
            || !RepositoryName.IsValid(Text(record["repository"]))
            || !IsTime(record["approvedAt"]))
        {
            return false;
        }

        if (record["paused"] is { } paused
            && (paused is not JsonObject pause || !Exactly(pause, PauseFields) || !IsTime(pause["at"]) || string.IsNullOrEmpty(Text(pause["reason"]))))
        {
            return false;
        }

        if (record["issues"] is not JsonArray issues || issues.Count is < 1 or > MaxIssues)
        {
            return false;
        }

        var seen = new HashSet<int>();
        foreach (var node in issues)
        {
            if (node is not JsonObject entry || !Exactly(entry, EntryFields)
                || Int(entry["issue"]) is not { } issue || issue is < 1 or > MaxIssue || !seen.Add(issue)
                || Text(entry["state"]) is not { } state || !States.Contains(state)
                || !IsTime(entry["at"]))
            {
                return false;
            }

            var reason = entry["reason"];
            var needsReason = state is "skipped" or "failed" or "removed";
            if (needsReason ? string.IsNullOrEmpty(Text(reason)) : reason is not null)
            {
                return false;
            }

            var terminal = entry["terminal"];
            var terminalOk = state switch
            {
                "starting" or "started" => IsTerminal(terminal),
                "failed" => terminal is null || IsTerminal(terminal),
                _ => terminal is null,
            };
            if (!terminalOk)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Exactly(JsonObject node, string[] fields) =>
        node.Count == fields.Length && fields.All(node.ContainsKey);

    private static int? Int(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var number) ? number : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static bool IsTime(JsonNode? node) =>
        Text(node) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _);

    private static DateTimeOffset Time(JsonNode? node) =>
        DateTimeOffset.Parse(Text(node)!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static bool IsTerminal(JsonNode? node) =>
        Text(node) is { } text && Guid.TryParseExact(text, "D", out _) && string.Equals(text, text.ToLowerInvariant(), StringComparison.Ordinal);

    /// <summary>
    /// BS10: the terminals that a batch shows as <c>starting</c>, whose run records must stay until they are settled; null
    /// when a record named as a batch cannot be read, so the caller removes nothing.
    /// </summary>
    internal static IReadOnlySet<string>? StartingTerminals(string folder)
    {
        var terminals = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists(folder))
            {
                return terminals;
            }

            foreach (var path in Directory.GetFileSystemEntries(folder, "*.json"))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                var info = new FileInfo(path);
                if (!RecordName().IsMatch(name) || info.LinkTarget is not null || (info.Attributes & FileAttributes.Directory) != 0)
                {
                    continue;
                }

                if (Read(path, name) is not { } record)
                {
                    return null;
                }

                terminals.UnionWith(Entries(record).Where(entry => Text(entry["state"]) == "starting").Select(entry => Text(entry["terminal"])!));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return terminals;
    }

    private static IEnumerable<JsonObject> Entries(JsonObject record) => record["issues"]!.AsArray().Select(node => node!.AsObject());

    /// <summary>BS5: no issue waiting or starting, and none this Switchboard started still in its first minute.</summary>
    private bool Finished(JsonObject record, DateTimeOffset now) =>
        Entries(record).All(entry => Text(entry["state"]) is not ("waiting" or "starting")
            && !(Text(entry["state"]) == "started" && Watched(entry, now)));

    /// <summary>BS12: started by this Switchboard since it started, and still in its first 60 seconds.</summary>
    private bool Watched(JsonObject entry, DateTimeOffset now) =>
        Text(entry["terminal"]) is { } terminal && ownStarts.ContainsKey(terminal) && now <= Time(entry["at"]) + Watch;

    /// <summary>
    /// BS6, BS10, BS12: records what has already happened, paused or not, however many runs are going. False when the
    /// record cannot be read or its change cannot be saved (BS4).
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private async Task<bool> SettleAsync(Batch batch, IReadOnlySet<string> listed, CancellationToken cancellationToken)
    {
        await starting.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var record = Read(batch.Path, batch.Name); // BS4: the record as it is now.
            if (record is null)
            {
                return false;
            }

            var changed = false;
            string? fault = null;
            foreach (var entry in Entries(record))
            {
                var terminal = Text(entry["terminal"]);
                switch (Text(entry["state"]))
                {
                    case "starting" when listed.Contains(terminal!) || File.Exists(System.IO.Path.Combine(RunsFolder, terminal + ".json")):
                        entry["state"] = "started"; // Its terminal did start; it keeps its `at` and is not watched.
                        changed = true;
                        break;
                    case "starting":
                        Fail(entry, DidNotStart, now);
                        fault ??= DidNotStart;
                        changed = true;
                        break;
                    case "started" when Watched(entry, now) && !listed.Contains(terminal!):
                        Fail(entry, EndedEarly, now);
                        fault ??= EndedEarly;
                        changed = true;
                        break;
                }
            }

            if (fault is not null && record["paused"] is null)
            {
                record["paused"] = Pause(fault, now);
            }

            return !changed || TryWrite(batch, record);
        }
        finally
        {
            starting.Gate.Release();
        }
    }

    private static void Fail(JsonObject entry, string reason, DateTimeOffset now)
    {
        entry["state"] = "failed";
        entry["reason"] = Cut(reason);
        entry["at"] = Stamp(now);
    }

    private static JsonObject Pause(string reason, DateTimeOffset now) => new() { ["at"] = Stamp(now), ["reason"] = Cut(reason) };

    /// <summary>BS4: a reason keeps its first 500 characters, so a record never grows past what BS3 reads.</summary>
    private static string Cut(string reason) => reason.Length <= MaxReason ? reason : reason[..MaxReason];

    private static string Stamp(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>
    /// BS8 to BS13: starts the batch's next waiting issue, skipping those that fail a check; at most one start. Full when
    /// 2 runs are going.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private async Task<Outcome> StartNextAsync(Batch batch, CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = clock.GetUtcNow();
            if (reads.TryGetValue(batch.Name, out var read) && now < read.ReadAgainAt)
            {
                return Outcome.Done; // BS13: not sooner than 60 seconds after a board that could not be read.
            }

            await starting.Gate.WaitAsync(cancellationToken);
            try
            {
                var record = Read(batch.Path, batch.Name);
                if (record is null || record["paused"] is not null || plans.Find(Text(record["plan"])!) is null || !Approved(StateDirectory, batch.Name, record))
                {
                    return Outcome.Done; // BS12, BS14.
                }

                if (Entries(record).FirstOrDefault(entry => Text(entry["state"]) == "waiting") is not { } next)
                {
                    return Outcome.Done;
                }

                var listed = await FactoryEndpoints.ListedAsync(terminals, cancellationToken); // BS7, BS9: counted again for every start, before any check.
                var going = FactoryEndpoints.RunRecords.Going(RunsFolder, listed, removeEnded: true);
                if (going.Count >= FactoryEndpoints.MaxRuns)
                {
                    return Outcome.Full;
                }

                var issue = Int(next["issue"])!.Value;
                var repository = Text(record["repository"])!;
                var elsewhere = StartedElsewhere(batch.Name, repository, issue);
                if (elsewhere is null)
                {
                    return Outcome.Done; // BS11: another record cannot be read now, so the starter cannot tell.
                }

                if (elsewhere.Value)
                {
                    if (!Skip(batch, issue, $"#{issue} was already started from another batch.")) // BS11
                    {
                        return Outcome.Done; // BS4: a change that cannot be written ends the round for this batch.
                    }

                    continue;
                }

                if (FactoryEndpoints.RunFolder(repository, plans, sessions, repositories) is not { } folder)
                {
                    if (!Skip(batch, issue, $"Switchboard knows no folder of {repository}. Start a plan or an agent in it first.")) // FR4
                    {
                        return Outcome.Done; // BS4: a change that cannot be written ends the round for this batch.
                    }

                    continue;
                }

                var (board, problem) = await FactoryEndpoints.BoardViewAsync(repository, gh, ghOptions.Value, cancellationToken); // FR3
                if (board is not null && board.Truncated)
                {
                    problem = $"{repository} has more than 200 open issues or pull requests, so Switchboard cannot tell whether #{issue} is ready.";
                }

                if (problem is not null)
                {
                    Unreadable(batch, problem, now); // BS13
                    return Outcome.Done;
                }

                reads.Remove(batch.Name); // BS13: a board read well sets the count back to 0.
                var item = board!.Items.FirstOrDefault(candidate => candidate.Number == issue);
                if (item is null)
                {
                    if (!Skip(batch, issue, $"#{issue} is not an open issue of {repository}."))
                    {
                        return Outcome.Done; // BS4: a change that cannot be written ends the round for this batch.
                    }

                    continue;
                }

                if (item.Status != IssueStatus.Ready)
                {
                    if (!Skip(batch, issue, $"#{issue} is not ready: {item.Reason}."))
                    {
                        return Outcome.Done; // BS4: a change that cannot be written ends the round for this batch.
                    }

                    continue;
                }

                if (going.Any(run => run.Issue == issue && string.Equals(run.Repository, repository, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!Skip(batch, issue, $"#{issue} already has an Agent in Chief. Look in Sessions.")) // FR5
                    {
                        return Outcome.Done; // BS4: a change that cannot be written ends the round for this batch.
                    }

                    continue;
                }

                await StartAsync(batch, issue, repository, folder, cancellationToken);
                return Outcome.Done; // BS8: one start per batch per round.
            }
            finally
            {
                starting.Gate.Release();
            }
        }
    }

    /// <summary>
    /// BS11: the issue is starting or started in another batch of the repository, finished batches included; null when
    /// another record cannot be read now.
    /// </summary>
    private bool? StartedElsewhere(string name, string repository, int issue)
    {
        var others = Scan().Where(other => other.Name != name).ToList();
        if (others.Any(other => other.Record is null))
        {
            return null;
        }

        return others.Any(other => other.Record is { } record
            && string.Equals(Text(record["repository"]), repository, StringComparison.OrdinalIgnoreCase)
            && Entries(record).Any(entry => Int(entry["issue"]) == issue && Text(entry["state"]) is "starting" or "started"));
    }

    /// <summary>BS9, BS12: marks the issue starting, starts it, and records how it went. Called inside the start lock.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private async Task StartAsync(Batch batch, int issue, string repository, string folder, CancellationToken stopping)
    {
        var terminal = Guid.NewGuid().ToString("D");
        var at = clock.GetUtcNow();
        var marked = Change(batch, issue, entry =>
        {
            entry["state"] = "starting";
            entry["at"] = Stamp(at);
            entry["terminal"] = terminal;
        });
        if (!marked)
        {
            return; // BS9: no longer waiting, paused, or not written: nothing starts.
        }

        string? failure;
        try
        {
            failure = await FactoryEndpoints.StartTerminalAsync(terminals, RunsFolder, folder, repository, issue, terminal);
        }
        catch (Exception error) when (error is not OperationCanceledException || !stopping.IsCancellationRequested)
        {
            // BS12: any other error starting the terminal is a fault too, a cancelled one included unless Switchboard stops; undone as FR8 undoes a single start's.
            try
            {
                await FactoryEndpoints.UndoStartAsync(terminals, RunsFolder, terminal);
            }
            catch (Exception undo) when (undo is not OperationCanceledException || !stopping.IsCancellationRequested)
            {
                // Best effort, as FR8: a record left behind keeps its slot until a listing shows the terminal gone.
            }

            failure = $"The Agent in Chief could not be started: {error.Message}";
        }

        var now = clock.GetUtcNow();
        if (failure is null)
        {
            if (Change(batch, issue, entry => entry["state"] = "started", expected: "starting"))
            {
                ownStarts[terminal] = at; // BS12: watched from its `at`.
            }

            return;
        }

        Change(batch, issue, entry => Fail(entry, failure, now), expected: "starting", pause: failure); // BS12
    }

    private bool Skip(Batch batch, int issue, string reason) =>
        Change(batch, issue, entry =>
        {
            entry["state"] = "skipped";
            entry["reason"] = Cut(reason);
            entry["at"] = Stamp(clock.GetUtcNow());
        });

    /// <summary>BS13: one more board that could not be read for this batch; the fifth in a row pauses it.</summary>
    private void Unreadable(Batch batch, string problem, DateTimeOffset now)
    {
        var failures = (reads.TryGetValue(batch.Name, out var read) ? read.Failures : 0) + 1;
        reads[batch.Name] = (failures, now + ReadAgainAfter);
        if (failures < FailedReadsToPause)
        {
            return;
        }

        var record = Read(batch.Path, batch.Name);
        if (record is not null && record["paused"] is null)
        {
            record["paused"] = Pause(problem, now);
            if (TryWrite(batch, record))
            {
                reads.Remove(batch.Name); // BS13: once paused, a resumed batch counts from 0 again.
            }
        }
    }

    /// <summary>
    /// BS4: changes one entry of the record as it is now, if it is still in the <paramref name="expected"/> state and
    /// the batch is not paused (or, with <paramref name="pause"/>, pauses it in the same write). True when written.
    /// </summary>
    private bool Change(Batch batch, int issue, Action<JsonObject> change, string expected = "waiting", string? pause = null)
    {
        var record = Read(batch.Path, batch.Name);
        if (record is null || (pause is null && expected == "waiting" && record["paused"] is not null))
        {
            return false;
        }

        var entry = Entries(record).FirstOrDefault(candidate => Int(candidate["issue"]) == issue);
        if (entry is null || Text(entry["state"]) != expected)
        {
            return false;
        }

        change(entry);
        if (pause is not null && record["paused"] is null)
        {
            record["paused"] = Pause(pause, clock.GetUtcNow());
        }

        return TryWrite(batch, record);
    }

    /// <summary>BS1, BS4: writes the record whole, private to Simon; a write that fails is lost and logged.</summary>
    private bool TryWrite(Batch batch, JsonObject record)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var temporary = System.IO.Path.Combine(Folder, $".{batch.Name}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.SetUnixFileMode(Folder, File.GetUnixFileMode(Folder) & OwnerOnlyFolder); // Takes group and other off; adds nothing.
            var mode = File.GetUnixFileMode(batch.Path) & OwnerOnlyFile;
            using (var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = OwnerOnlyFile,
            }))
            {
                var bytes = Encoding.UTF8.GetBytes(record.ToJsonString());
                if (bytes.Length > MaxRecordBytes)
                {
                    throw new IOException("The record would be over 64 KiB."); // BS4: never a record BS3 refuses.
                }

                stream.Write(bytes);
            }

            File.SetUnixFileMode(temporary, mode);
            File.Move(temporary, batch.Path, overwrite: true);
            if (Text(record["plan"]) is { } plan)
            {
                plans.Touch(plan); // BS20: open pages show the plan's batch as it is now.
            }

            return true; // BS4: saved once renamed.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Switchboard could not save the batch {File}: {Kind}", batch.Name + ".json", error.GetType().Name);
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Best effort: its name is never read as a record (BS15).
            }

            return false;
        }
    }
}

/// <summary>Runs <see cref="BatchStarter"/> in the background (BS6): soon after the start, then every 10 seconds.</summary>
internal sealed class BatchStarterService(BatchStarter starter, IOptions<BatchStarterOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(options.Value.FirstMilliseconds, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await starter.RunRoundAsync(stoppingToken);
                await Task.Delay(options.Value.EveryMilliseconds, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Switchboard is stopping.
        }
    }
}
