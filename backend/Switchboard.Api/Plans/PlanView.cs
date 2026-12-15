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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unreadable)
{
    public static PlanView Of(PlanEntry entry) => new(entry.Plan, WorkflowView.Of(entry.Workflow), entry.Unreadable);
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
