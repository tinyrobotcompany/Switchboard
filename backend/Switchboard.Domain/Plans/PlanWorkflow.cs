namespace Switchboard.Domain.Plans;

/// <summary>
/// The workflow version a plan follows, as read from its copy under <c>&lt;state&gt;/plans/_workflows/</c>
/// (ADR-0014): its steps and approvals to draw, and the base question ids the plan rules check.
/// </summary>
public sealed record PlanWorkflow(
    string Name,
    int Version,
    IReadOnlyList<WorkflowStep> Steps,
    IReadOnlyList<WorkflowApproval> Approvals,
    IReadOnlyList<string> QuestionIds)
{
    /// <summary>
    /// The version in a <c>{ name, version }</c> object as the schemas mean it: any integral number, 1 and 1.0 alike,
    /// from 1 up to <see cref="int.MaxValue"/>. Read the same way everywhere, so no reader skips what another checks.
    /// </summary>
    public static bool TryVersion(System.Text.Json.JsonElement named, out int version)
    {
        version = 0;
        if (!named.TryGetProperty("version", out var value) || value.ValueKind != System.Text.Json.JsonValueKind.Number
            || !value.TryGetDouble(out var number) || !double.IsInteger(number) || number < 1 || number > int.MaxValue)
        {
            return false;
        }

        version = (int)number;
        return true;
    }
}

/// <summary>A workflow step, and the approval that closes it, if any.</summary>
public sealed record WorkflowStep(string Id, string Name, string? Approval);

/// <summary>An approval point: its id, the step it closes and what Simon does there.</summary>
public sealed record WorkflowApproval(string Id, string Step, string What);
