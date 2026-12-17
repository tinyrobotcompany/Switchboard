using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>
/// APB3, APB5: the stack review rules (docs/contracts/stack-review.md) run the same shared table as
/// .github/scripts/stack-review-contract.test.mjs, so the backend refuses exactly the reviews the contract refuses, in
/// the same words.
/// </summary>
public sealed class StackReviewRulesTests
{
    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var item in Table()["cases"]!.AsArray())
        {
            data.Add((string)item!["name"]!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_shared_stack_review_case_gets_the_first_problem_it_names_or_none(string name) // APB3, APB5
    {
        var item = Table()["cases"]!.AsArray().Single(c => (string)c!["name"]! == name)!;
        var plan = PlanFixtures.Plan("good/plant-care-a1");
        var review = JsonNode.Parse(File.ReadAllText(PlanFixtures.PathOf("good/plant-care-a1/stack-review.json")))!;
        var output = plan["outputs"]!.AsArray().Single(o => (string)o!["kind"]! == "stackReview")!.DeepClone();
        Patch(review, item["review"]);
        Patch(output, item["output"]);

        Assert.Equal((string?)item["problem"], StackReviewRules.Problems(PlanFixtures.Element(review.AsObject()), PlanFixtures.Element(plan), PlanFixtures.Element(output.AsObject())).FirstOrDefault());
    }

    [Fact]
    public void The_hostile_review_is_sound_so_every_reader_must_show_its_text_as_text() // APB3
    {
        var plan = PlanFixtures.Plan("good/plant-care-a1");
        var review = JsonNode.Parse(File.ReadAllText(PlanFixtures.PathOf("stack-review/hostile.json")))!.AsObject();
        var output = plan["outputs"]!.AsArray().Single()!.AsObject();

        Assert.Empty(StackReviewRules.Problems(PlanFixtures.Element(review), PlanFixtures.Element(plan), PlanFixtures.Element(output)));
    }

    [Fact]
    public void A_review_of_another_shape_is_a_problem_never_an_exception() // APB3
    {
        var plan = PlanFixtures.Element(PlanFixtures.Plan("good/plant-care-a1"));
        var output = PlanFixtures.Element(PlanFixtures.Plan("good/plant-care-a1")["outputs"]!.AsArray().Single()!.AsObject());
        foreach (var text in new[] { "{}", """{"planId":"plant-care","standard":7,"layers":[],"facts":[]}""", """{"layers":[null],"facts":[{}]}""" })
        {
            Assert.NotEmpty(StackReviewRules.Problems(PlanFixtures.Element(JsonNode.Parse(text)!.AsObject()), plan, output));
        }
    }

    private static void Patch(JsonNode root, JsonNode? sets)
    {
        foreach (var set in sets?.AsArray() ?? [])
        {
            var keys = ((string)set![0]!).Split('/')[1..];
            var parent = keys[..^1].Aggregate(root, (node, key) => node is JsonArray array ? array[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)]! : node[key]!);
            var value = set[1]?.DeepClone();
            if (parent is JsonArray list)
            {
                list[int.Parse(keys[^1], System.Globalization.CultureInfo.InvariantCulture)] = value;
            }
            else
            {
                parent[keys[^1]] = value;
            }
        }
    }

    private static JsonObject Table() => JsonNode.Parse(File.ReadAllText(PlanFixtures.PathOf("stack-review-cases.json")))!.AsObject();
}
