using System.Text.Json;

namespace Switchboard.Domain.Plans;

/// <summary>
/// A plan as Switchboard shows it: its last good state (plan.json, checked and with its secrets hidden), the workflow
/// it follows or null when that copy could not be read, and whether plan.json can no longer be read
/// (docs/contracts/plan-state.md). <see cref="Plan"/> is an immutable JSON value.
/// </summary>
public sealed record PlanEntry(string Id, JsonElement Plan, PlanWorkflow? Workflow, bool Unreadable);
