using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Plans;

/// <summary>
/// Archive, restore and delete a plan from the Plan tab (Simon, 2026-12-16; rules K1–K4). Only the plan's own folder in
/// Switchboard's state is moved or removed: <c>&lt;state&gt;/plans/&lt;id&gt;</c> or its archived copy in
/// <c>&lt;state&gt;/archive/plans/&lt;id&gt;</c>. Never the project folder, and never anything a link points to. Its
/// planner is ended first (after Simon confirms in the Plan tab), so nothing keeps writing to a plan that is gone (R26).
/// </summary>
public static class PlanKeepEndpoints
{
    private const string NotThere = "This plan is no longer there. Reload the page.";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static void MapPlanKeeping(this WebApplication app)
    {
        app.MapPost("/api/plans/{id}/archive", (string id, ITerminalHost terminals, IOptions<LocalServerOptions> options) =>
            OwnId(id) is not { } plan ? NotFound() : ChangeAsync(plan, Listed(options), terminals,
                folder => MoveWithRecord(options.Value.StateDirectory, plan, folder, Archive(options, plan), "Switchboard could not archive the plan. Try again.", toArchive: true),
                check: () => ArchiveIsOwn(options.Value.StateDirectory)
                    ? Taken(Archive(options, plan), "Switchboard could not archive the plan. Try again.")
                    : Error(StatusCodes.Status409Conflict, "Switchboard could not archive the plan: its archive folder is not its own.")));
        app.MapPost("/api/plans/archived/{id}/restore", (string id, ITerminalHost terminals, IOptions<LocalServerOptions> options) =>
            OwnId(id) is not { } plan ? NotFound() : ChangeAsync(plan, Path.Combine(options.Value.StateDirectory, "archive", "plans"), terminals,
                folder => MoveWithRecord(options.Value.StateDirectory, plan, folder, PlanLocks.FolderIn(Listed(options), plan), "A plan with this name is in the list. Archive or delete it first.", toArchive: false), stopPlanner: false));
        app.MapDelete("/api/plans/{id}", (string id, ITerminalHost terminals, IOptions<LocalServerOptions> options) =>
            OwnId(id) is not { } plan ? NotFound() : ChangeAsync(plan, Listed(options), terminals, folder => DeleteWithRecord(options.Value.StateDirectory, plan, folder, archived: false)));
        app.MapDelete("/api/plans/archived/{id}", (string id, ITerminalHost terminals, IOptions<LocalServerOptions> options) =>
            OwnId(id) is not { } plan ? NotFound() : ChangeAsync(plan, Path.Combine(options.Value.StateDirectory, "archive", "plans"), terminals, folder => DeleteWithRecord(options.Value.StateDirectory, plan, folder, archived: true)));
    }

    /// <summary>The archived plans, for the Plan tab's "Archived" list: their id and idea, read from plan.json or start.json.</summary>
    public static IReadOnlyList<object> ReadArchived(string stateDirectory)
    {
        var archive = Path.Combine(stateDirectory, "archive", "plans");
        if (!Directory.Exists(archive) || !ArchiveIsOwn(stateDirectory))
        {
            return [];
        }

        var archived = new List<(string Id, string Idea)>();
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(archive))
            {
                var id = Path.GetFileName(folder);
                if (PlanId.IsValid(id) && new DirectoryInfo(folder).LinkTarget is null && IdeaOf(folder) is { } idea)
                {
                    archived.Add((id, SecretMask.Hide(idea)!));
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return []; // Never fails the plan list (R25).
        }

        return [.. archived.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a =>
            new ArchivedView(a.Id, a.Idea, PlanLocks.RecordedPlanner(stateDirectory, a.Id, archived: true)))];
    }

    private sealed record ArchivedView(string Id, string Idea,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? PlannerTerminal);

    /// <summary>
    /// The plan id as one folder name of Switchboard's own naming, or null: checked against the id pattern, then reduced to
    /// a file name, before any path is built from it (CodeQL cs/path-injection).
    /// </summary>
    private static string? OwnId(string id) => PlanId.IsValid(id) && Path.GetFileName(id) is { } name && name == id ? name : null;

    private static Task<IResult> NotFound() => Task.FromResult(Error(StatusCodes.Status404NotFound, NotThere));

    private static string Listed(IOptions<LocalServerOptions> options) => Path.Combine(options.Value.StateDirectory, "plans");

    private static string Archive(IOptions<LocalServerOptions> options, string id) => PlanLocks.FolderIn(Path.Combine(options.Value.StateDirectory, "archive", "plans"), id);

    private static async Task<IResult> ChangeAsync(
        string id, string parent, ITerminalHost terminals, Func<string, IResult?> change, bool stopPlanner = true, Func<IResult?>? check = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id))
        {
            return Error(StatusCodes.Status404NotFound, NotThere);
        }

        // One change to this plan at a time, shared with sends of answers (R7), so two clicks never act twice.
        var gate = PlanLocks.For(id);
        await gate.WaitAsync();
        try
        {
            var folder = PlanLocks.FolderIn(parent, id);
            // Checked before any change: a real folder, not a link; and what would refuse the change (R10).
            var archived = Path.GetFileName(Path.GetDirectoryName(parent)) == "archive";
            if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget is not null
                || archived && !ArchiveIsOwn(Path.GetDirectoryName(Path.GetDirectoryName(parent))!))
            {
                return Error(StatusCodes.Status404NotFound, NotThere);
            }

            if (check?.Invoke() is { } refused)
            {
                return refused;
            }

            var state = archived ? Path.GetDirectoryName(Path.GetDirectoryName(parent))! : Path.GetDirectoryName(parent)!;
            var planner = PlanLocks.RecordedPlanner(state, id, archived);
            var running = planner is not null && (await terminals.ListAsync(CancellationToken.None)).Any(t => t.Id == planner);
            if (!archived && !running && StillStarting(state, id, folder))
            {
                return Error(StatusCodes.Status409Conflict, "This plan is still starting. Try again in a moment."); // R21
            }

            if (stopPlanner && running)
            {
                await terminals.StopAsync(planner!, CancellationToken.None);
            }

            // Only the record move or removal is under the lock every connect shares, after the slow terminal steps (CF2):
            // a moving record still cannot escape a connection scan (CP14).
            await PlanLocks.Connects.WaitAsync();
            try
            {
                return change(folder) ?? Results.NoContent();
            }
            finally
            {
                PlanLocks.Connects.Release();
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>A recent private start record whose planner has not written plan.json or appeared yet (R21, CP17).</summary>
    private static bool StillStarting(string state, string id, string folder)
    {
        var now = DateTimeOffset.UtcNow;
        return !File.Exists(Path.Combine(folder, "plan.json")) && PlanLocks.StartRecordedAt(state, id) is { } at
            && at <= now && at > now - StartWindow;
    }

    private static readonly TimeSpan StartWindow = TimeSpan.FromMinutes(1);

    /// <summary>The archive folders are Switchboard's own, never links to somewhere else (R22).</summary>
    private static bool ArchiveIsOwn(string stateDirectory)
    {
        var archive = new DirectoryInfo(Path.Combine(stateDirectory, "archive"));
        var plans = new DirectoryInfo(Path.Combine(stateDirectory, "archive", "plans"));
        return archive.LinkTarget is null && plans.LinkTarget is null && !File.Exists(archive.FullName) && !File.Exists(plans.FullName);
    }

    private static IResult? Taken(string target, string taken) =>
        Directory.Exists(target) || File.Exists(target) || new FileInfo(target).LinkTarget is not null ? Error(StatusCodes.Status409Conflict, taken) : null;

    /// <summary>Move the record and plan together under the existing plan lock, restoring the record if the plan move fails.</summary>
    private static IResult? MoveWithRecord(string state, string id, string folder, string target, string taken, bool toArchive)
    {
        if (Taken(target, taken) is { } refused) return refused;
        if (OperatingSystem.IsWindows()) return Move(folder, target, taken);
        try
        {
            var moved = PlanLocks.MoveRecord(state, id, toArchive);
            var result = Move(folder, target, taken);
            if (result is not null && moved) PlanLocks.MoveRecord(state, id, !toArchive);
            return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, "Switchboard could not move the plan and its planner record. Try again.");
        }
    }

    private static IResult? DeleteWithRecord(string state, string id, string folder, bool archived)
    {
        try
        {
            // Keep the plan available for retry if its record cannot be removed (PF4).
            PlanLocks.RemoveRecord(state, id, archived);
            return Delete(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, "Switchboard could not delete all of the plan. Reload the page and try again.");
        }
    }

    private static IResult? Move(string folder, string target, string taken)
    {
        if (Taken(target, taken) is { } refused)
        {
            return refused;
        }

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!, OwnerOnly);
            }

            Directory.Move(folder, target);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, "Switchboard could not move the plan. Try again.");
        }
    }

    /// <summary>Removes the plan folder. Links inside it are removed as links: what they point to is never touched.</summary>
    private static IResult? Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, "Switchboard could not delete all of the plan. Reload the page and try again.");
        }
    }

    private static string? IdeaOf(string folder) => Read(folder, "plan.json", root => root.GetProperty("idea").GetString())
        ?? Read(folder, "start.json", root => root.GetProperty("idea").GetString());

    private static string? Read(string folder, string name, Func<JsonElement, string?> value)
    {
        var file = new FileInfo(Path.Combine(folder, name));
        if (!file.Exists || file.LinkTarget is not null || file.Length > 1024 * 1024)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            return value(document.RootElement);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);
}
