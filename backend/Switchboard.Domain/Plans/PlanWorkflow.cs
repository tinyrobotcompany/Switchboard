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
    // Copies of the lists given, so a workflow cannot change after it is built (the catalog keeps it as read).
    public IReadOnlyList<WorkflowStep> Steps { get; } = [.. Steps];

    public IReadOnlyList<WorkflowApproval> Approvals { get; } = [.. Approvals];

    public IReadOnlyList<string> QuestionIds { get; } = [.. QuestionIds];

    /// <summary>
    /// The version in a <c>{ name, version }</c> object as the schemas mean it: any integral number, 1 and 1.0 alike,
    /// from 1 up to <see cref="int.MaxValue"/>, read exactly (as a decimal, never through a double, so 1.0000000000000001 is
    /// not 1). Read the same way everywhere, so no reader skips what another checks.
    /// </summary>
    public static bool TryVersion(System.Text.Json.JsonElement named, out int version)
    {
        version = 0;
        if (!named.TryGetProperty("version", out var value) || value.ValueKind != System.Text.Json.JsonValueKind.Number
            || !value.TryGetDecimal(out var number) || decimal.Truncate(number) != number || number < 1 || number > int.MaxValue)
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
