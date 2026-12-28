using System.Text.Json;
using System.Text.Json.Serialization;
using Switchboard.Domain.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// One plan as the browser receives it (frontend/app/_plan/api.ts, <c>PlanEntry</c>): its state, its workflow summary
/// or null, and <c>unreadable: true</c> only when plan.json can no longer be read and this is its last good state.
/// </summary>
internal sealed record PlanView(
    JsonElement Plan,
    WorkflowView? Workflow,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unreadable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Sent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? PlannerTerminal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StartedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] object? Batch = null)
{
    private static readonly System.Text.RegularExpressions.Regex ReplyFile = new(@"^(?<target>(?:Q|F)-[0-9]{2,3}|S[0-9]{1,2}|A[0-9]{1,2})-r(?<revision>[0-9]{1,19})\.json$"); // ASCII digits only (R15).

    public static PlanView Of(PlanEntry entry) => new(entry.Plan, WorkflowView.Of(entry.Workflow), entry.Unreadable);

    /// <summary>
    /// With <c>sent</c>: the questions with a reply file still in the replies folder, saved and not yet read (the planner
    /// moves what it read to <c>replies/done/</c>), whatever their revision, so the Plan tab never offers them again (R23).
    /// </summary>
    public static PlanView Of(PlanEntry entry, string stateDirectory)
    {
        var start = PlanId.IsValid(entry.Id) ? PlanLocks.StartRecordedAt(stateDirectory, entry.Id) : null;
        return Of(entry) with
        {
            Sent = SentOf(entry.Plan, stateDirectory),
            PlannerTerminal = RecordedOf(entry.Id, stateDirectory),
            Batch = PlanId.IsValid(entry.Id) ? Factory.BatchApprovalEndpoints.Summary(stateDirectory, entry.Id) : null, // BA21
            StartedAt = start <= DateTimeOffset.UtcNow ? start : null
        };
    }

    // PRR1: only private metadata supplies the planner identity.
    private static string? RecordedOf(string planId, string stateDirectory) =>
        PlanId.IsValid(planId)
            ? PlanLocks.RecordedPlanner(stateDirectory, planId) : null;

    private static IReadOnlyList<string> SentOf(JsonElement plan, string stateDirectory) =>
        plan.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { } planId && PlanId.IsValid(planId)
            ? [.. Unread(Path.Combine(stateDirectory, "plans", planId, "replies")).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>The targets with a reply file in this replies folder that the planner has not read yet. A link is never read.</summary>
    internal static IReadOnlySet<string> Unread(string repliesFolder)
    {
        try
        {
            var folder = new DirectoryInfo(repliesFolder);
            if (!folder.Exists || folder.LinkTarget is not null)
            {
                return new HashSet<string>();
            }

            return folder.EnumerateFiles()
                .Select(file => ReplyFile.Match(file.Name))
                .Where(match => match.Success && long.TryParse(match.Groups["revision"].Value, out _))
                .Select(match => match.Groups["target"].Value)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>();
        }
    }
}

/// <summary>The steps and approvals of the workflow version a plan follows (<c>WorkflowSummary</c>).</summary>
internal sealed record WorkflowView(string Name, int Version, IReadOnlyList<StepView> Steps, IReadOnlyList<ApprovalView> Approvals)
{
    public static WorkflowView? Of(PlanWorkflow? workflow) => workflow is null
        ? null
        : new(workflow.Name, workflow.Version,
            [.. workflow.Steps.Select(step => new StepView(step.Id, step.Name))],
            [.. workflow.Approvals.Select(approval => new ApprovalView(approval.Id, approval.Step, approval.What))]);
}

internal sealed record StepView(string Id, string Name);

internal sealed record ApprovalView(string Id, string Step, string What);
