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

    /// <summary>Switchboard's own record of the terminal Simon connected as a plan's planner (CP4): outside the plan folder.</summary>
    public static string ConnectionFile(string stateDirectory, string planId) =>
        FolderIn(Path.Combine(stateDirectory, "planners"), planId) + ".json";

    /// <summary>
    /// The plan's recorded planner (CP1, CP5): the terminal Simon connected it to, or else the one Switchboard started it in, as
    /// recorded in start.json (rule R6). Both are written by Switchboard only. plan.json's <c>planner.terminal</c>, or any
    /// other file the agent writes in its plan folder, is never used to choose where to type or what to end.
    /// </summary>
    public static string? RecordedPlanner(string stateDirectory, string planId, string planFolder)
    {
        var start = Path.Combine(planFolder, "start.json");
        var connection = ConnectionFile(stateDirectory, planId);
        // A connection older than start.json is an earlier plan's with the same id (CP4); a linked folder is never read (CP11).
        var current = ConnectionsAreOwn(stateDirectory)
            && (!File.Exists(start) || File.GetLastWriteTimeUtc(connection) >= File.GetLastWriteTimeUtc(start));
        return (current ? TerminalIn(connection) : null) ?? TerminalIn(start);
    }

    /// <summary>Whether <c>&lt;state&gt;/planners</c> is absent or a real folder of Switchboard's own, never a link (CP11).</summary>
    public static bool ConnectionsAreOwn(string stateDirectory)
    {
        var folder = new DirectoryInfo(Path.Combine(stateDirectory, "planners"));
        return folder.LinkTarget is null && !File.Exists(folder.FullName);
    }

    /// <summary>The terminal a small JSON file of Switchboard's names; null for a link, a file over 32 KiB or anything unreadable (CP11).</summary>
    private static string? TerminalIn(string path)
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
                && document.RootElement.TryGetProperty("terminal", out var terminal) && terminal.ValueKind == System.Text.Json.JsonValueKind.String
                ? terminal.GetString()
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
