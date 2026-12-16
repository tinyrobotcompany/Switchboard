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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Sent = null)
{
    private static readonly System.Text.RegularExpressions.Regex ReplyFile = new(@"^(?<target>(?:Q|F)-[0-9]{2,3}|S[0-9]{1,2})-r(?<revision>[0-9]{1,9})\.json$"); // ASCII digits only (R15).

    public static PlanView Of(PlanEntry entry) => new(entry.Plan, WorkflowView.Of(entry.Workflow), entry.Unreadable);

    /// <summary>
    /// With <c>sent</c>: the questions with a reply file for the plan's current revision, saved and not yet read by the
    /// planner, so the Plan tab never offers them again (R13). A replies folder that is a link is never read.
    /// </summary>
    public static PlanView Of(PlanEntry entry, string stateDirectory) => Of(entry) with { Sent = SentOf(entry.Plan, stateDirectory) };

    private static IReadOnlyList<string> SentOf(JsonElement plan, string stateDirectory)
    {
        try
        {
            if (!plan.TryGetProperty("id", out var id) || id.GetString() is not { } planId || !PlanId.IsValid(planId)
                || !plan.TryGetProperty("revision", out var revision) || !revision.TryGetInt64(out var current))
            {
                return [];
            }

            var folder = new DirectoryInfo(Path.Combine(stateDirectory, "plans", planId, "replies"));
            if (!folder.Exists || folder.LinkTarget is not null)
            {
                return [];
            }

            return [.. folder.EnumerateFiles()
                .Select(file => ReplyFile.Match(file.Name))
                .Where(match => match.Success
                    && long.TryParse(match.Groups["revision"].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var revisionOfFile)
                    && revisionOfFile == current)
                .Select(match => match.Groups["target"].Value)
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return [];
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
