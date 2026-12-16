using System.Collections.Concurrent;

namespace Switchboard.Api.Plans;

/// <summary>
/// One change to a plan at a time (rule R7): a send of answers, an archive, a restore or a delete of the same plan never
/// run together, so a send never writes into a plan folder that is being moved or removed. Only valid plan ids get one.
/// </summary>
internal static class PlanLocks
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.Ordinal);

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
