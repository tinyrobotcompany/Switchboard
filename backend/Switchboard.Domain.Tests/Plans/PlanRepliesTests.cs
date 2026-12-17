using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>
/// The reply rules (#171, contract "Replies"): the same shared table as .github/scripts/plan-contracts.test.mjs, so the
/// backend refuses exactly what the contract refuses, in the same words.
/// </summary>
public sealed class PlanRepliesTests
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
    public void Every_shared_reply_case_gets_the_problem_it_names_or_none(string name) // APB7, APB8: approvals and comments too
    {
        var item = Table()["cases"]!.AsArray().Single(c => (string)c!["name"]! == name)!;
        var plan = PlanFixtures.Plan($"good/{(string)item["plan"]!}");
        if (item["patch"]?["waitingFor"] is { } waiting)
        {
            plan["waitingFor"] = waiting.DeepClone();
        }

        foreach (var (id, status) in item["patch"]?["questions"]?.AsObject() ?? [])
        {
            plan["questions"]!.AsArray().Single(q => (string)q!["id"]! == id)!["status"] = status!.DeepClone();
        }

        var given = item["reply"]!;
        var reply = new PlanReply(
            (string?)given["planId"] ?? (string)plan["id"]!,
            (long?)given["revision"] ?? (long)plan["revision"]!,
            (string)given["kind"]!,
            (string)given["target"]!,
            (string?)given["text"],
            given["part"] is JsonObject part ? new PlanReplyPart((string)part["output"]!, (string)part["id"]!) : null); // APB8

        Assert.Equal((string?)item["problem"], PlanReplies.Problems(reply, PlanFixtures.Element(plan)).FirstOrDefault());
    }

    private static JsonObject Table() => JsonNode.Parse(File.ReadAllText(PlanFixtures.PathOf("reply-cases.json")))!.AsObject();
}
