using System.Collections.Concurrent;

namespace Switchboard.Api.Plans;

/// <summary>
/// One change to a plan at a time (rule R7): a send of answers, an archive, a restore or a delete of the same plan never
/// run together, so a send never writes into a plan folder that is being moved or removed. Only valid plan ids get one.
/// </summary>
public static class PlanLocks
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.Ordinal);

    /// <summary>
    /// The full path of one plan's folder inside <paramref name="parent"/>: resolved, then checked to stay inside it, before
    /// anything is read, moved or removed there (CodeQL cs/path-injection). Ids are checked against the id pattern first.
    /// </summary>
    public static string FolderIn(string parent, string planId)
    {
        var root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, planId));
        if (!full.StartsWith(root, StringComparison.Ordinal) || full.Length == root.Length)
        {
            throw new ArgumentException("not a plan folder name", nameof(planId));
        }

        return full;
    }

    public static SemaphoreSlim For(string planId) => Locks.GetOrAdd(planId, _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// The terminal Switchboard started the plan's planner in, as it recorded it in the plan's start.json (rule R6).
    /// plan.json's <c>planner.terminal</c> is written by the agent, so it is never used to choose where to type or what to end.
    /// </summary>
    public static string? PlannerTerminal(string planFolder)
    {
        var file = new FileInfo(Path.Combine(planFolder, "start.json"));
        try
        {
            // The metadata checks sit inside the try too, so a record that changes or turns unreadable is null, never an error (PRR1).
            if (!file.Exists || file.LinkTarget is not null || file.Length > 32 * 1024)
            {
                return null;
            }

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            return document.RootElement.TryGetProperty("terminal", out var terminal) && terminal.ValueKind == System.Text.Json.JsonValueKind.String
                ? terminal.GetString()
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
    /// <summary>Serializes connection uniqueness checks with all record moves (CP14).</summary>
    public static SemaphoreSlim Connects { get; } = new(1, 1);

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Switchboard's own planner record for a plan (PF4), outside the plan folder the agent writes in: listed plans' in
    /// <c>&lt;state&gt;/planners</c>, archived plans' in <c>&lt;state&gt;/archive/planners</c>, so they never share one.
    /// </summary>
    public static string RecordFile(string stateDirectory, string planId, bool archived = false) =>
        FolderIn(RecordsFolder(stateDirectory, archived), planId) + ".json";

    public static string RecordsFolder(string stateDirectory, bool archived = false) =>
        archived ? Path.Combine(stateDirectory, "archive", "planners") : Path.Combine(stateDirectory, "planners");

    /// <summary>
    /// The plan's recorded planner (PRR1): the terminal in Switchboard's own record, written when it started the plan
    /// or when Simon connected it. Nothing in the plan folder (plan.json, start.json, their times) ever chooses it (PRR3).
    /// </summary>
    public static string? RecordedPlanner(string stateDirectory, string planId, bool archived = false) =>
        RecordsAreOwn(stateDirectory, archived) ? Field(RecordFile(stateDirectory, planId, archived), "terminal") : null;

    /// <summary>When Switchboard recorded the plan's start, by the record's own <c>connectedAt</c>; null for a connect's record or none (PRR3).</summary>
    public static DateTimeOffset? StartRecordedAt(string stateDirectory, string planId) =>
        RecordsAreOwn(stateDirectory, archived: false)
        && Field(RecordFile(stateDirectory, planId), "source") == "start"
        && Field(RecordFile(stateDirectory, planId), "connectedAt") is { } at
        && DateTimeOffset.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;

    /// <summary>Whether a records folder (and the archive above it) is absent or a real folder, never a link (PF4).</summary>
    public static bool RecordsAreOwn(string stateDirectory, bool archived = false)
    {
        var folders = archived
            ? new[] { Path.Combine(stateDirectory, "archive"), RecordsFolder(stateDirectory, archived: true) }
            : [RecordsFolder(stateDirectory)];
        return folders.All(path => new DirectoryInfo(path).LinkTarget is null && !File.Exists(path));
    }

    /// <summary>
    /// Writes a listed plan's record through a private temporary file and a rename (PF1), in a folder made 0700 even when
    /// it already exists; never through a link (PF2). On failure nothing is left behind and it answers false (PF2).
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public static bool WriteRecord(string stateDirectory, string planId, string terminal, bool atStart)
    {
        var folder = RecordsFolder(stateDirectory);
        var final = RecordFile(stateDirectory, planId);
        var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            if (!RecordsAreOwn(stateDirectory))
            {
                return false;
            }

            Directory.CreateDirectory(folder, OwnerOnly);
            File.SetUnixFileMode(folder, OwnerOnly);
            if (!RecordsAreOwn(stateDirectory))
            {
                return false; // Made a link meanwhile.
            }

            var text = new System.Text.Json.Nodes.JsonObject
            {
                ["schemaVersion"] = 1,
                ["terminal"] = terminal,
                ["connectedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture), // PF1
                ["source"] = atStart ? "start" : "connect",
            }.ToJsonString();
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = PrivateFile }))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            }

            File.Move(temporary, final, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The temporary file is never read.
            }

            return false;
        }
    }

    /// <summary>Moves a record without replacing an existing destination; callers hold the plan lock (PF4, PF6).</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public static bool MoveRecord(string stateDirectory, string planId, bool toArchive)
    {
        if (!RecordsAreOwn(stateDirectory, archived: !toArchive))
        {
            throw new IOException("The source records folder is not a real folder.");
        }
        var from = new FileInfo(RecordFile(stateDirectory, planId, archived: !toArchive));
        if (from.LinkTarget is not null) throw new IOException("The source record is a link.");
        if (!from.Exists) return false;
        if (!RecordsAreOwn(stateDirectory, archived: toArchive))
        {
            throw new IOException("The destination records folder is not a real folder.");
        }
        var target = RecordFile(stateDirectory, planId, archived: toArchive);
        if (File.Exists(target) || Directory.Exists(target) || new FileInfo(target).LinkTarget is not null)
        {
            throw new IOException("The destination record already exists.");
        }
        var folder = RecordsFolder(stateDirectory, archived: toArchive);
        Directory.CreateDirectory(folder, OwnerOnly);
        File.SetUnixFileMode(folder, OwnerOnly);
        File.Move(from.FullName, target);
        return true;
    }

    /// <summary>Removes a plan's record (PF4); a link is removed as a link, and nothing is deleted through a linked folder.</summary>
    public static void RemoveRecord(string stateDirectory, string planId, bool archived)
    {
        if (!RecordsAreOwn(stateDirectory, archived))
        {
            return;
        }

        var file = new FileInfo(RecordFile(stateDirectory, planId, archived));
        if (file.Exists || file.LinkTarget is not null)
        {
            file.Delete();
        }
    }

    /// <summary>Whether a plan id still has a record, listed or archived: a new plan never takes it (PF4).</summary>
    public static bool HasRecord(string stateDirectory, string planId) =>
        File.Exists(RecordFile(stateDirectory, planId)) || File.Exists(RecordFile(stateDirectory, planId, archived: true))
        || new FileInfo(RecordFile(stateDirectory, planId)).LinkTarget is not null
        || new FileInfo(RecordFile(stateDirectory, planId, archived: true)).LinkTarget is not null;

    /// <summary>A string field of a small JSON file of Switchboard's; null for a link, a file over 32 KiB or anything unreadable (PRR1).</summary>
    private static string? Field(string path, string name)
    {
        var file = new FileInfo(path);
        try
        {
            // The metadata checks sit inside the try too, so a record that changes or turns unreadable is null, never an error (PRR1).
            if (!file.Exists || file.LinkTarget is not null || file.Length > 32 * 1024)
            {
                return null;
            }

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
