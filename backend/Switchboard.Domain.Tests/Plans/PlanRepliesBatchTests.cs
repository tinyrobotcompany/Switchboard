using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>BA1, BA15: when A6 is given by approving a batch, and that it never fails open (review on #262).</summary>
public sealed class PlanRepliesBatchTests
{
    private static readonly PlanWorkflow Standard4 = new("standard", 4, [new WorkflowStep("S11", "Build", "A6")], [new WorkflowApproval("A6", "S11", "the batch")], []);

    private static JsonObject Plan() => PlanFixtures.Plan("batch/coding-factory"); // Waiting for A6 at S11 under standard 4.

    [Fact]
    public void A6_at_S11_under_standard_4_is_given_by_a_batch() // BA1
    {
        Assert.True(PlanReplies.ApprovesBatch(PlanFixtures.Element(Plan()), Standard4));
    }

    [Fact]
    public void Under_standard_3_A6_stays_as_it_was() // BA2
    {
        Assert.False(PlanReplies.ApprovesBatch(PlanFixtures.Element(Plan()), Standard4 with { Version = 3 }));
    }

    [Fact]
    public void A_workflow_without_A6_at_S11_is_not_a_batch_approval() // BA1
    {
        Assert.False(PlanReplies.ApprovesBatch(PlanFixtures.Element(Plan()), new PlanWorkflow("standard", 4, [new WorkflowStep("S10", "Build", "A6")], [new WorkflowApproval("A6", "S10", "x")], [])));
    }

    [Theory]
    [InlineData("standard", 4, true)]
    [InlineData("standard", 7, true)]
    [InlineData("standard", 3, false)]
    [InlineData("other", 4, false)]
    public void Without_a_readable_copy_the_plans_recorded_workflow_decides(string name, int version, bool batch) // BA15: never fails open
    {
        var plan = Plan();
        plan["workflow"] = new JsonObject { ["name"] = name, ["version"] = version };

        Assert.Equal(batch, PlanReplies.ApprovesBatch(PlanFixtures.Element(plan), null));
    }

    [Fact]
    public void Without_a_readable_copy_a_plan_with_no_workflow_record_is_not_a_batch_approval()
    {
        var plan = Plan();
        plan["workflow"] = "standard-4";

        Assert.False(PlanReplies.ApprovesBatch(PlanFixtures.Element(plan), null));
    }

    [Fact]
    public void A_plan_not_waiting_for_A6_is_not_a_batch_approval()
    {
        var plan = Plan();
        plan["waitingFor"] = null;

        Assert.False(PlanReplies.ApprovesBatch(PlanFixtures.Element(plan), Standard4));
    }
}
