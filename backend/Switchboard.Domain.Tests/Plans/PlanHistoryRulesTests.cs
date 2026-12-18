using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>
/// Recorded outputs in the plan history (docs/rules/RR-review-recorded.md): the shared table in
/// test/fixtures/plan/history-cases.json, which .github/scripts/plan-contracts.test.mjs reads too (RR7).
/// </summary>
public sealed class PlanHistoryRulesTests
{
    private static readonly PlanWorkflow Workflow = PlanFixtures.Workflow();

    public static TheoryData<string> Cases()
    {
        var names = new TheoryData<string>();
        foreach (var item in Table()["cases"]!.AsArray())
        {
            names.Add((string)item!["name"]!);
        }

        return names;
    }

    [Fact]
    public void The_plan_waiting_for_A1_keeps_the_rules() // RR6
    {
        Assert.Empty(PlanRules.Problems("plant-care", PlanFixtures.Element(PlanFixtures.Plan("good/plant-care-a1")), Workflow, PlanFixtures.FilesOf("good/plant-care-a1")));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_shared_history_case_gets_exactly_the_problems_it_names(string name) // RR2, RR3, RR4, RR5, RR6, RR7, RR11, RR13, RR14, RR15
    {
        var item = Table()["cases"]!.AsArray().Single(c => (string)c!["name"]! == name)!;
        var plan = PlanFixtures.Plan("good/plant-care-a1");
        var files = PlanFixtures.FilesOf("good/plant-care-a1").ToList();
        if (item["patch"] is JsonObject patch)
        {
            foreach (var output in patch["outputs"]?.AsArray() ?? [])
            {
                plan["outputs"]!.AsArray().Add(output!.DeepClone());
            }

            files.AddRange((patch["files"]?.AsArray() ?? []).Select(f => (string)f!));

            if (patch.ContainsKey("waitingFor"))
            {
                plan["waitingFor"] = patch["waitingFor"]?.DeepClone();
            }

            foreach (var (id, status) in patch["steps"]?.AsObject() ?? [])
            {
                plan["steps"]!.AsArray().Single(s => (string)s!["id"]! == id)!["status"] = status!.DeepClone();
            }
        }

        foreach (var entry in item["history"]!.AsArray())
        {
            plan["history"]!.AsArray().Add(entry!.DeepClone());
        }

        var expected = item["problems"]!.AsArray().Select(p => (string)p!).ToList();
        Assert.Equal(expected, PlanRules.Problems("plant-care", PlanFixtures.Element(plan), Workflow, files));
    }

    private static JsonObject Table() => JsonNode.Parse(File.ReadAllText(PlanFixtures.PathOf("history-cases.json")))!.AsObject();
}
