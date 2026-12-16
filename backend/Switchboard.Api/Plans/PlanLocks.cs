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
        if (!file.Exists || file.LinkTarget is not null || file.Length > 32 * 1024)
        {
            return null;
        }

        try
        {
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
}
