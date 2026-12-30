using System.Text.Json;
using Switchboard.Application.Plans;
using Switchboard.Domain.Plans;

namespace Switchboard.Application.Tests.Plans;

/// <summary>
/// The plans Switchboard has read (#168): a plan read once keeps its last good state when its file can no longer be
/// read, marked unreadable; a plan never read successfully is not listed (docs/contracts/plan-state.md).
/// </summary>
public sealed class PlanCatalogTests
{
    private static readonly PlanWorkflow Standard = new("standard", 1, [new("S1", "Intake", null)], [], []);

    [Fact]
    public void Reading_the_same_plan_again_is_no_change_so_nothing_is_sent_again()
    {
        var catalog = new PlanCatalog();
        catalog.Read("apple", State("apple", 3), new("standard", 1, [new("S1", "Intake", null)], [new("A1", "S2", "Approve")], ["Q-01"]));
        var version = catalog.Version;

        // Read afresh: equal values in new objects, as the watcher gives them on a re-read.
        catalog.Read("apple", State("apple", 3), new("standard", 1, [new("S1", "Intake", null)], [new("A1", "S2", "Approve")], ["Q-01"]));

        Assert.Equal(version, catalog.Version);
    }

    [Fact]
    public void A_plan_read_again_with_another_workflow_is_a_change()
    {
        var catalog = new PlanCatalog();
        catalog.Read("apple", State("apple", 3), Standard);
        var version = catalog.Version;

        catalog.Read("apple", State("apple", 3), null);

        Assert.True(catalog.Version > version);
    }

    [Fact]
    public void A_plan_stays_readable_after_the_document_it_was_read_from_is_disposed()
    {
        var catalog = new PlanCatalog();
        using (var document = JsonDocument.Parse("""{ "id": "apple", "revision": 3 }"""))
        {
            catalog.Read("apple", document.RootElement, null);
        }

        Assert.Equal(3, catalog.Find("apple")!.Plan.GetProperty("revision").GetInt32());
    }

    [Fact]
    public void A_plan_s_workflow_cannot_be_changed_behind_the_catalog_s_back()
    {
        var catalog = new PlanCatalog();
        var steps = new List<WorkflowStep> { new("S1", "Intake", null) };
        catalog.Read("apple", State("apple", 3), new PlanWorkflow("standard", 1, steps, [], []));

        steps.Add(new("S2", "Scan", null));

        Assert.Single(catalog.Find("apple")!.Workflow!.Steps);
    }

    [Fact]
    public void A_new_catalog_lists_no_plans()
    {
        Assert.Empty(new PlanCatalog().All());
        Assert.Equal(0, new PlanCatalog().Version);
    }

    [Fact]
    public void A_plan_read_is_listed_with_its_workflow_ordered_by_id()
    {
        var catalog = new PlanCatalog();

        catalog.Read("zebra", State("zebra", 1), null);
        catalog.Read("apple", State("apple", 3), Standard);

        Assert.Collection(
            catalog.All(),
            apple => Assert.Equal(("apple", 3, Standard, false), (apple.Id, Revision(apple), apple.Workflow, apple.Unreadable)),
            zebra => Assert.Equal(("zebra", 1, (PlanWorkflow?)null, false), (zebra.Id, Revision(zebra), zebra.Workflow, zebra.Unreadable)));
    }

    [Fact]
    public void A_plan_refused_after_a_good_read_keeps_its_last_good_state_marked_unreadable()
    {
        var catalog = new PlanCatalog();
        catalog.Read("plan", State("plan", 4), Standard);

        catalog.Refused("plan");

        var entry = Assert.Single(catalog.All());
        Assert.True(entry.Unreadable);
        Assert.Equal(4, Revision(entry));
        Assert.Equal(Standard, entry.Workflow);
    }

    [Fact]
    public void A_good_read_after_a_refusal_makes_the_plan_readable_again()
    {
        var catalog = new PlanCatalog();
        catalog.Read("plan", State("plan", 4), Standard);
        catalog.Refused("plan");

        catalog.Read("plan", State("plan", 5), Standard);

        var entry = Assert.Single(catalog.All());
        Assert.False(entry.Unreadable);
        Assert.Equal(5, Revision(entry));
    }

    [Fact]
    public void A_plan_never_read_successfully_is_not_listed()
    {
        var catalog = new PlanCatalog();

        catalog.Refused("never");

        Assert.Empty(catalog.All());
        Assert.Null(catalog.Find("never"));
        Assert.Equal(0, catalog.Version);
    }

    [Fact]
    public void A_plan_whose_folder_is_gone_is_no_longer_listed()
    {
        var catalog = new PlanCatalog();
        catalog.Read("plan", State("plan", 1), null);

        catalog.Gone("plan");
        catalog.Gone("unknown");

        Assert.Empty(catalog.All());
        Assert.Null(catalog.Find("plan"));
    }

    [Fact]
    public void Each_change_is_given_once_in_change_order_with_removals()
    {
        var catalog = new PlanCatalog();
        catalog.Read("a", State("a", 1), null);
        var seen = catalog.Version;

        catalog.Read("b", State("b", 1), null);
        catalog.Read("a", State("a", 2), null);
        catalog.Gone("b");

        var changes = catalog.ChangesSince(seen);
        Assert.Equal(catalog.Version, changes.Version);
        Assert.Collection(
            changes.Plans,
            a => Assert.Equal(("a", 2), (a.Id, Revision(a.Entry!))),
            b => Assert.Equal(("b", (PlanEntry?)null), (b.Id, b.Entry)));
        Assert.Empty(catalog.ChangesSince(catalog.Version).Plans);
    }

    [Fact]
    public void Refusing_a_plan_already_unreadable_is_not_a_change()
    {
        var catalog = new PlanCatalog();
        catalog.Read("plan", State("plan", 1), null);
        catalog.Refused("plan");
        var version = catalog.Version;

        catalog.Refused("plan");

        Assert.Equal(version, catalog.Version);
    }

    [Fact]
    public async Task A_waiter_is_released_by_the_next_change_and_at_once_when_already_behind()
    {
        var catalog = new PlanCatalog();
        var waiting = catalog.WaitForChangeAsync(0, CancellationToken.None);
        Assert.False(waiting.IsCompleted);

        catalog.Read("plan", State("plan", 1), null);

        await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(catalog.WaitForChangeAsync(0, CancellationToken.None).IsCompleted);
    }

    [Fact]
    public async Task A_waiter_stops_when_cancelled()
    {
        var catalog = new PlanCatalog();
        using var cancel = new CancellationTokenSource();
        var waiting = catalog.WaitForChangeAsync(0, cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    private static JsonElement State(string id, int revision) => JsonSerializer.SerializeToElement(new { id, revision });

    private static int Revision(PlanEntry entry) => entry.Plan.GetProperty("revision").GetInt32();
}
