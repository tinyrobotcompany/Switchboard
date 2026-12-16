using System.Text.Json;
using Switchboard.Domain.Plans;

namespace Switchboard.Api.Plans;

/// <summary>A new project's or existing folder's repository, as start.json records it.</summary>
public sealed record StartingRepository(string Path, string? Name, bool IsNew);

/// <summary>A plan Switchboard started whose planner has not written plan.json yet (#197, B2).</summary>
public sealed record StartingPlan(string Id, string Idea, StartingRepository Repository, string Agent, string Terminal, DateTimeOffset StartedAt);

/// <summary>
/// The plans still starting: a plan folder of Switchboard's own with a fresh, readable start.json and no plan.json yet
/// (option A, Simon, #170; listed for the Plan tab in #197). Anything else is a failed or foreign start and is skipped,
/// never an error: an old or unreadable start.json, a link in place of the folder or the file, or one too large.
/// </summary>
public static class StartingPlans
{
    /// <summary>How long a plan counts as starting before its planner is taken to have failed.</summary>
    public static readonly TimeSpan For = TimeSpan.FromMinutes(10);

    private const int MaxBytes = 32 * 1024; // As the request start.json is written from.

    public static IReadOnlyList<StartingPlan> Read(string plans)
    {
        if (!Directory.Exists(plans))
        {
            return [];
        }

        var starting = new List<StartingPlan>();
        foreach (var folder in Directory.EnumerateDirectories(plans))
        {
            var id = System.IO.Path.GetFileName(folder);
            var start = new FileInfo(System.IO.Path.Combine(folder, "start.json"));
            if (!PlanId.IsValid(id) || new DirectoryInfo(folder).LinkTarget is not null || start.LinkTarget is not null || !start.Exists
                || start.Length > MaxBytes || File.Exists(System.IO.Path.Combine(folder, "plan.json"))
                || DateTime.UtcNow - start.LastWriteTimeUtc > For)
            {
                continue;
            }

            if (Parse(id, start) is { } plan)
            {
                starting.Add(plan);
            }
        }

        return [.. starting.OrderBy(plan => plan.Id, StringComparer.Ordinal)];
    }

    private static StartingPlan? Parse(string id, FileInfo start)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(start.FullName));
            var root = document.RootElement;
            var repository = root.GetProperty("repository");
            return root.GetProperty("idea").GetString() is { } idea
                && repository.GetProperty("path").GetString() is { } path
                && root.GetProperty("agent").GetString() is { } agent
                && root.GetProperty("terminal").GetString() is { } terminal
                ? new StartingPlan(id, idea, new StartingRepository(path, repository.GetProperty("name").GetString(), repository.GetProperty("isNew").GetBoolean()),
                    agent, terminal, new DateTimeOffset(start.LastWriteTimeUtc, TimeSpan.Zero))
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null; // Unreadable: a failed start, not one in progress.
        }
    }
}
