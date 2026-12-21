using System.Text.Json;
using Switchboard.Domain.Plans;

namespace Switchboard.Application.Plans;

/// <summary>A plan changed at <paramref name="Version"/>: its entry now, or null once its folder is gone.</summary>
public sealed record PlanChange(long Version, string Id, PlanEntry? Entry);

/// <summary>The plans changed after a version, in change order, and the catalog's current version.</summary>
public sealed record PlanChanges(long Version, IReadOnlyList<PlanChange> Plans);

/// <summary>
/// The plans Switchboard has read (#168). A plan read once keeps its last good state when its file can no longer be
/// read, marked unreadable; a plan never read successfully is not listed (docs/contracts/plan-state.md). Like the
/// session catalog, every change gets the next version, so a reader that remembers the last version it saw gets each
/// changed plan once, in its latest state. Safe to use from several threads.
/// </summary>
public sealed class PlanCatalog
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, PlanChange> plans = new(StringComparer.Ordinal);
    private long version;
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The version of the latest change; 0 before the first.</summary>
    public long Version
    {
        get
        {
            lock (gate)
            {
                return version;
            }
        }
    }

    /// <summary>A good read of the plan: its checked state, with secrets hidden, and its workflow if readable.</summary>
    public void Read(string id, JsonElement plan, PlanWorkflow? workflow) => Change(id, old =>
        old is { Unreadable: false } && old.Plan.GetRawText() == plan.GetRawText() && SameWorkflow(old.Workflow, workflow)
            ? old // Read again unchanged: no change, so nothing is sent again.
            : new PlanEntry(id, plan.Clone(), workflow, Unreadable: false)); // Its own copy: outlives the caller's document.

    private static bool SameWorkflow(PlanWorkflow? a, PlanWorkflow? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.Name == b.Name && a.Version == b.Version
            && a.Steps.SequenceEqual(b.Steps) && a.Approvals.SequenceEqual(b.Approvals) && a.QuestionIds.SequenceEqual(b.QuestionIds));

    /// <summary>The plan's file could not be read: its last good state stays, marked unreadable.</summary>
    public void Refused(string id) => Change(id, old => old is null or { Unreadable: true } ? old : old with { Unreadable = true });

    /// <summary>
    /// Something the plan is shown with changed outside its file (its private planner record, CF1): the plan is sent
    /// again as it is. Nothing for a plan that is not listed.
    /// </summary>
    public void Touch(string id) => Change(id, old => old is null ? null : old with { });

    /// <summary>The plan's folder or file is gone.</summary>
    public void Gone(string id) => Change(id, _ => null);

    /// <summary>Every listed plan, ordered by id.</summary>
    public IReadOnlyList<PlanEntry> All()
    {
        lock (gate)
        {
            return [.. plans.Values.Where(p => p.Entry is not null).OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => p.Entry!)];
        }
    }

    public PlanEntry? Find(string id)
    {
        lock (gate)
        {
            return plans.GetValueOrDefault(id)?.Entry;
        }
    }

    public PlanChanges ChangesSince(long since)
    {
        lock (gate)
        {
            return new PlanChanges(version, [.. plans.Values.Where(p => p.Version > since).OrderBy(p => p.Version)]);
        }
    }

    /// <summary>Completes once the catalog is past <paramref name="since"/>; at once if it already is.</summary>
    public Task WaitForChangeAsync(long since, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return version > since ? Task.CompletedTask : changed.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Replaces the plan's entry by <paramref name="next"/>'s answer; no change when it answers the same entry.</summary>
    private void Change(string id, Func<PlanEntry?, PlanEntry?> next)
    {
        TaskCompletionSource waiting;
        lock (gate)
        {
            var old = plans.GetValueOrDefault(id)?.Entry;
            var entry = next(old);
            if (ReferenceEquals(entry, old))
            {
                return;
            }

            plans[id] = new PlanChange(++version, id, entry);
            waiting = changed;
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        waiting.SetResult();
    }
}
