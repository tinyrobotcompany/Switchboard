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
    /// Every connect, across all plans, one at a time (CP14): the check that a terminal is no other plan's planner and the
    /// write that records it are never interleaved with another connect.
    /// </summary>
    public static SemaphoreSlim Connects { get; } = new(1, 1);

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Switchboard's own planner record for a plan (CP4), outside the plan folder the agent writes in: listed plans' in
    /// <c>&lt;state&gt;/planners</c>, archived plans' in <c>&lt;state&gt;/archive/planners</c>, so they never share one.
    /// </summary>
    public static string RecordFile(string stateDirectory, string planId, bool archived = false) =>
        FolderIn(RecordsFolder(stateDirectory, archived), planId) + ".json";

    public static string RecordsFolder(string stateDirectory, bool archived = false) =>
        archived ? Path.Combine(stateDirectory, "archive", "planners") : Path.Combine(stateDirectory, "planners");

    /// <summary>
    /// The plan's recorded planner (CP1, CP5): the terminal in Switchboard's own record, written when it started the plan
    /// or when Simon connected it. Nothing in the plan folder (plan.json, start.json, their times) ever chooses it (CP17).
    /// </summary>
    public static string? RecordedPlanner(string stateDirectory, string planId, bool archived = false) =>
        RecordsAreOwn(stateDirectory, archived) ? Field(RecordFile(stateDirectory, planId, archived), "terminal") : null;

    /// <summary>When Switchboard recorded the plan's start, by the record's own <c>connectedAt</c>; null for a connect's record or none (CP16).</summary>
    public static DateTimeOffset? StartRecordedAt(string stateDirectory, string planId) =>
        RecordsAreOwn(stateDirectory, archived: false)
        && Field(RecordFile(stateDirectory, planId), "source") == "start"
        && Field(RecordFile(stateDirectory, planId), "connectedAt") is { } at
        && DateTimeOffset.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;

    /// <summary>Whether a records folder (and the archive above it) is absent or a real folder, never a link (CP11).</summary>
    public static bool RecordsAreOwn(string stateDirectory, bool archived = false)
    {
        var folders = archived
            ? new[] { Path.Combine(stateDirectory, "archive"), RecordsFolder(stateDirectory, archived: true) }
            : [RecordsFolder(stateDirectory)];
        return folders.All(path => new DirectoryInfo(path).LinkTarget is null && !File.Exists(path));
    }

    /// <summary>
    /// Writes a listed plan's record through a private temporary file and a rename (CP4), in a folder made 0700 even when
    /// it already exists; never through a link (CP11). On failure nothing is left behind and it answers false (CP13).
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
                ["connectedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture), // CP12
                ["source"] = atStart ? "start" : "connect", // CP16: only a start's record means "still starting".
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

    /// <summary>Moves a plan's record between listed and archived with the plan (CP4); never through a link.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public static void MoveRecord(string stateDirectory, string planId, bool toArchive)
    {
        if (!RecordsAreOwn(stateDirectory, archived: false) || !RecordsAreOwn(stateDirectory, archived: true))
        {
            return;
        }

        var from = new FileInfo(RecordFile(stateDirectory, planId, archived: !toArchive));
        if (!from.Exists || from.LinkTarget is not null)
        {
            return;
        }

        var folder = RecordsFolder(stateDirectory, archived: toArchive);
        Directory.CreateDirectory(folder, OwnerOnly);
        File.Move(from.FullName, RecordFile(stateDirectory, planId, archived: toArchive), overwrite: true);
    }

    /// <summary>Removes a plan's record (CP4); a link is removed as a link, and nothing is deleted through a linked folder.</summary>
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

    /// <summary>Whether a plan id still has a record, listed or archived: a new plan never takes it (CP4).</summary>
    public static bool HasRecord(string stateDirectory, string planId) =>
        File.Exists(RecordFile(stateDirectory, planId)) || File.Exists(RecordFile(stateDirectory, planId, archived: true))
        || new FileInfo(RecordFile(stateDirectory, planId)).LinkTarget is not null;

    /// <summary>A string field of a small JSON file of Switchboard's; null for a link, a file over 32 KiB or anything unreadable (CP11).</summary>
    private static string? Field(string path, string name)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null || file.Length > 32 * 1024)
        {
            return null;
        }

        try
        {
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
