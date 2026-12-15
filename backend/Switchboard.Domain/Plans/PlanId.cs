using System.Text.RegularExpressions;

namespace Switchboard.Domain.Plans;

/// <summary>
/// A plan's id, which is also its folder's name under <c>&lt;state&gt;/plans/</c> (plan-state.schema.json, planId):
/// lower case letters, digits and <c>-</c>, at most 64 characters. So <c>_workflows</c>, <c>..</c> and any path are not
/// plan ids, and only <c>&lt;state&gt;/plans/&lt;id&gt;/plan.json</c> can be read as a plan.
/// </summary>
public static partial class PlanId
{
    public static bool IsValid(string? id) => id is not null && Pattern().IsMatch(id);

    // \z, not $: $ would also match before a final line break.
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
