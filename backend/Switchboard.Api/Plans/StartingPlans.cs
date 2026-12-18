using System.Text.Json;
using Switchboard.Api.Terminals;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Plans;

/// <summary>A new project's or existing folder's repository, as start.json records it.</summary>
public sealed record StartingRepository(string Path, string? Name, bool IsNew);

/// <summary>A plan Switchboard started whose planner has not written plan.json yet (#197, B2).</summary>
public sealed record StartingPlan(string Id, string Idea, StartingRepository Repository, string Agent, string Terminal, DateTimeOffset StartedAt);

/// <summary>
/// The plans still starting: a readable start.json, a recent private start record and no plan.json yet
/// (option A, Simon, #170; listed for the Plan tab in #197). Anything else is a failed or foreign start and is skipped,
/// never an error: an old or unreadable start.json, a link in place of the folder or the file, or one too large.
/// </summary>
public static class StartingPlans
{
    /// <summary>How long a plan counts as starting before its planner is taken to have failed.</summary>
    public static readonly TimeSpan For = TimeSpan.FromMinutes(10);

    private const int MaxBytes = 32 * 1024; // As the request start.json is written from.

    /// <summary>The plans to list as starting: only complete start files in plan folders of Switchboard's own naming.</summary>
    public static IReadOnlyList<StartingPlan> Read(string plans)
    {
        var starting = new List<StartingPlan>();
        foreach (var start in RecentStartFiles(plans))
        {
            var folder = start.Directory!;
            if (PlanId.IsValid(folder.Name) && folder.LinkTarget is null && Parse(folder.Name, start) is { } plan)
            {
                starting.Add(plan);
            }
        }

        return [.. starting.OrderBy(plan => plan.Id, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether a start still in progress names this folder. It reads only the folder, so a start file too incomplete
    /// to list still blocks a second planner there (#197 review): the guard is never weaker than listing.
    /// </summary>
    public static bool Names(string plans, string folder) =>
        RecentStartFiles(plans).Any(start => PathOf(start) is { } path && string.Equals(path, folder, ProjectFolder.PathComparison));

    /// <summary>Start files with a private start record from the last ten minutes, before plan.json exists (PRR3).</summary>
    private static IEnumerable<FileInfo> RecentStartFiles(string plans)
    {
        if (!Directory.Exists(plans))
        {
            yield break;
        }

        foreach (var folder in Directory.EnumerateDirectories(plans))
        {
            var start = new FileInfo(System.IO.Path.Combine(folder, "start.json"));
            if (start.LinkTarget is null && start.Exists && start.Length <= MaxBytes && !File.Exists(System.IO.Path.Combine(folder, "plan.json"))
                && new DirectoryInfo(folder).LinkTarget is null && PlanId.IsValid(System.IO.Path.GetFileName(folder))
                && PlanLocks.RecordedPlanner(System.IO.Path.GetDirectoryName(plans)!, System.IO.Path.GetFileName(folder)) is not null
                && PlanLocks.StartRecordedAt(System.IO.Path.GetDirectoryName(plans)!, System.IO.Path.GetFileName(folder)) is { } at
                && at <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow - at <= For)
            {
                yield return start;
            }
        }
    }

    private static string? PathOf(FileInfo start)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(start.FullName));
            return document.RootElement.GetProperty("repository").GetProperty("path").GetString();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null; // Unreadable: it names no folder.
        }
    }

    private static StartingPlan? Parse(string id, FileInfo start)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(start.FullName));
            var root = document.RootElement;
            var repository = root.GetProperty("repository");
            var state = start.Directory!.Parent!.Parent!.FullName;
            return root.GetProperty("idea").GetString() is { } idea
                && repository.GetProperty("path").GetString() is { } path
                && root.GetProperty("agent").GetString() is { } agent
                && PlanLocks.RecordedPlanner(state, id) is { } terminal
                && PlanLocks.StartRecordedAt(state, id) is { } startedAt
                // Every text is masked as a plan's is (PSEC-04, #197 review): a key in the idea is never shown.
                ? new StartingPlan(id, SecretMask.Hide(idea)!, new StartingRepository(SecretMask.Hide(path)!, SecretMask.Hide(repository.GetProperty("name").GetString()), repository.GetProperty("isNew").GetBoolean()),
                    agent, terminal, startedAt)
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null; // Unreadable: a failed start, not one in progress.
        }
    }
}
