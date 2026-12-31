using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>
/// The plan rules a schema cannot express (docs/contracts/plan-state.md; <c>planProblems</c> in
/// .github/scripts/plan-contracts.mjs): the backend applies the same rules to the same fixtures.
/// </summary>
public sealed class PlanRulesTests
{
    private static readonly PlanWorkflow Workflow = PlanFixtures.Workflow();

    [Theory]
    [InlineData("plant-care-a1", -1)]
    [InlineData("plant-care-a1", 32)]
    [InlineData("plant-care-s3", 1)]
    public void Invalid_opening_revision_cannot_change_the_reply_revision(string fixture, int opening) // AR5
    {
        var folder = $"good/{fixture}";
        var plan = PlanFixtures.Plan(folder);
        plan["waitingFor"]!["approvalRevision"] = opening;
        var element = PlanFixtures.Element(plan);
        Assert.Contains(PlanRules.Problems("plant-care", element, Workflow, PlanFixtures.FilesOf(folder)),
            problem => problem.Contains("approvalRevision", StringComparison.Ordinal));
        Assert.Equal((long)plan["revision"]!, PlanReplies.ReplyRevision(element));
    }

    [Theory]
    [InlineData("good/plant-care-s3", "plant-care")]
    [InlineData("good/plant-care-a2", "plant-care")]
    [InlineData("good/switchboard-build", "switchboard-plan")]
    [InlineData("hostile", "hostile")]
    public void Every_good_fixture_and_the_hostile_one_keep_the_rules(string folder, string id)
    {
        var plan = PlanFixtures.Plan(folder);
        Assert.Equal(id, (string?)plan["id"]);

        Assert.Empty(PlanRules.Problems(id, PlanFixtures.Element(plan), Workflow, PlanFixtures.FilesOf(folder)));
    }

    [Fact]
    public void A_plan_in_a_folder_of_another_name_is_refused()
    {
        var problems = Problems("good/plant-care-a2", _ => { }, folder: "other-plan");

        Assert.Contains(problems, p => p.Contains("the plan's id is not its folder's name", StringComparison.Ordinal));
    }

    [Fact]
    public void Repository_setup_accepts_an_open_question_in_S8() // RSU6
    {
        var problems = Problems("good/plant-care-a2", p =>
        {
            Status(p, "S6", "done");
            Status(p, "S7", "done");
            Status(p, "S8", "waitingForSimon");
            p["waitingFor"] = Waiting("answers", "S8");
            var q = Copy(p["questions"]![0]!, ("id", "F-02"), ("step", "S8"), ("status", "open"));
            q["answer"] = q["answeredAt"] = q["source"] = null;
            p["questions"]!.AsArray().Add(q);
        });

        Assert.Empty(problems);
    }

    public static TheoryData<string, Action<JsonObject>, string> BrokenPlans => new()
    {
        { "steps reversed", p => Reverse(p["steps"]!.AsArray()), "steps must be" },
        { "another version", p => p["workflow"]!["version"] = 2, "follows workflow standard 2, not standard 1" },
        { "wrong approval", p => p["waitingFor"]!["approval"] = "A3", "A3 does not close S6" },
        { "unknown output", p => p["waitingFor"]!["outputs"] = new JsonArray("missing"), "unknown output missing" },
        { "missing output file", p => p["outputs"]![0]!["file"] = "gone.md", "gone.md is missing" },
        { "not waiting", p => p["steps"]![5]!["status"] = "working", "S6 must be waitingForSimon" },
        { "reason missing", p => { p["steps"]![1]!["status"] = "notApplicable"; p["steps"]![1]!["notApplicableReason"] = null; }, "S2 needs a reason" },
        { "reason without n/a", p => p["steps"]![1]!["notApplicableReason"] = "because", "S2 has a reason but is not \"not applicable\"" },
        { "open with answer", p => p["questions"]![0]!["status"] = "open", "Q-01: an open question has no answer" },
        { "answered without answer", p => p["questions"]![0]!["answer"] = null, "Q-01: an answered question needs its answer and date" },
        { "unknown base question", p => p["questions"]!.AsArray().Add(Copy(p["questions"]![0]!, ("id", "Q-99"))), "Q-99 is not a base question" },
        { "follow-up in S3", p => p["questions"]!.AsArray().Add(Copy(p["questions"]![0]!, ("id", "F-01"), ("step", "S3"))), "F-01: follow-up questions belong to S4" },
        { "question twice", p => p["questions"]!.AsArray().Add(p["questions"]![0]!.DeepClone()), "question Q-01 appears twice" },
        { "output twice", p => p["outputs"]!.AsArray().Add(p["outputs"]![0]!.DeepClone()), "output prd appears twice" },
        { "base question missing", p => RemoveQuestion(p, "Q-21"), "S3 is done but base question Q-21 is missing" },
        { "base question later", p => p["questions"]![0]!["status"] = "later", "S3 is done but Q-01 is still later" },
        { "step started early", p => { p["steps"]![2]!["status"] = "notStarted"; }, "has started, but the earlier step S3 has not" },
        { "waiting for nothing", p => p["waitingFor"] = null, "S6 is waitingForSimon, but the plan waits for nothing" },
    };

    [Theory]
    [MemberData(nameof(BrokenPlans))]
    public void A_plan_that_breaks_a_rule_is_refused_for_that_reason(string _, Action<JsonObject> change, string reason)
    {
        var problems = Problems("good/plant-care-a2", change);

        Assert.Contains(problems, p => p.Contains(reason, StringComparison.Ordinal));
    }

    public static TheoryData<string, Action<JsonObject>, string> BrokenWaits => new()
    {
        { "answers outside S3 and S4", p => { p["waitingFor"] = Waiting("answers", "S5"); p["steps"]![2]!["status"] = "done"; Status(p, "S5", "waitingForSimon"); }, "answers are only waited for in S3 or S4" },
        { "answers with none open", p => { foreach (var q in p["questions"]!.AsArray()) Answer(q!); }, "waiting for answers in S3, but it has no open question" },
        { "follow-ups outside S4", p => p["waitingFor"] = Waiting("followUpsDone", "S3"), "the end of the follow-up questions is only waited for in S4" },
        { "another step waits", p => Status(p, "S1", "waitingForSimon"), "S1 is waitingForSimon, but the plan waits for S3" },
    };

    [Theory]
    [MemberData(nameof(BrokenWaits))]
    public void What_a_plan_waits_for_must_be_possible(string _, Action<JsonObject> change, string reason)
    {
        var problems = Problems("good/plant-care-s3", change);

        Assert.Contains(problems, p => p.Contains(reason, StringComparison.Ordinal));
    }

    [Fact]
    public void Without_its_workflow_a_plan_is_still_checked_for_the_rules_that_need_none()
    {
        var plan = PlanFixtures.Plan("good/plant-care-a2");
        plan["questions"]!.AsArray().Add(plan["questions"]![0]!.DeepClone());

        var problems = PlanRules.Problems("plant-care", PlanFixtures.Element(plan), null, PlanFixtures.FilesOf("good/plant-care-a2"));

        Assert.Contains("question Q-01 appears twice", problems);
        Assert.DoesNotContain(problems, p => p.Contains("steps must be", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> Problems(string fixture, Action<JsonObject> change, string folder = "plant-care")
    {
        var plan = PlanFixtures.Plan(fixture);
        change(plan);
        return PlanRules.Problems(folder, PlanFixtures.Element(plan), Workflow, PlanFixtures.FilesOf(fixture));
    }

    private static void Reverse(JsonArray array)
    {
        var items = array.Select(item => item!.DeepClone()).Reverse().ToList();
        array.Clear();
        foreach (var item in items)
        {
            array.Add(item);
        }
    }

    private static JsonNode Copy(JsonNode node, params (string Name, string Value)[] changes)
    {
        var copy = node.DeepClone().AsObject();
        foreach (var (name, value) in changes)
        {
            copy[name] = value;
        }

        return copy;
    }

    private static void RemoveQuestion(JsonObject plan, string id)
    {
        var questions = plan["questions"]!.AsArray();
        questions.Remove(questions.First(q => (string?)q!["id"] == id));
    }

    private static JsonObject Waiting(string kind, string step) =>
        new() { ["kind"] = kind, ["step"] = step, ["approval"] = null, ["outputs"] = new JsonArray() };

    private static void Status(JsonObject plan, string step, string status) =>
        plan["steps"]!.AsArray().First(s => (string?)s!["id"] == step)!["status"] = status;

    private static void Answer(JsonNode question)
    {
        question["status"] = "answered";
        question["answer"] = "yes";
        question["answeredAt"] = "2026-12-14T10:00:00Z";
        question["source"] = "tab";
    }
}
