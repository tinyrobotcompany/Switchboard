using System.Text.Json;

namespace Switchboard.Domain.Plans;

/// <summary>One reply from Simon, as the Plan tab sends it (contract "Replies").</summary>
public sealed record PlanReply(string PlanId, long Revision, string Kind, string Target, string? Text);

/// <summary>
/// Whether a reply may act on the plan as it now stands (PIX-09, contract "Replies"): the same rules and sentences as
/// replyProblems in .github/scripts/plan-contracts.mjs, checked against the same shared table of cases.
/// </summary>
public static class PlanReplies
{
    public static IReadOnlyList<string> Problems(PlanReply reply, JsonElement plan)
    {
        if (reply.PlanId != plan.GetProperty("id").GetString())
        {
            return ["the reply is for another plan"];
        }

        if (reply.Revision != plan.GetProperty("revision").GetInt64())
        {
            return ["the plan has moved on: reload it"];
        }

        var waiting = plan.GetProperty("waitingFor");
        var waitingKind = waiting.ValueKind == JsonValueKind.Object ? waiting.GetProperty("kind").GetString() : null;
        if (reply.Target.StartsWith("Q-", StringComparison.Ordinal) || reply.Target.StartsWith("F-", StringComparison.Ordinal))
        {
            JsonElement? found = null;
            foreach (var candidate in plan.GetProperty("questions").EnumerateArray())
            {
                if (candidate.GetProperty("id").GetString() == reply.Target)
                {
                    found = candidate;
                    break;
                }
            }

            if (found is not { } question)
            {
                return [$"there is no question {reply.Target}"];
            }

            var status = question.GetProperty("status").GetString();
            if (status is "answered" or "notApplicable")
            {
                return [$"{reply.Target} is already answered"];
            }

            if (reply.Kind == "later" && status == "later")
            {
                return [$"{reply.Target} is already left for later"];
            }

            if (waitingKind != "answers" || waiting.GetProperty("step").GetString() != question.GetProperty("step").GetString())
            {
                return [$"the plan is not waiting for an answer to {reply.Target}"];
            }

            return [];
        }

        if (reply.Kind is "followUpsDone" or "moreFollowUps")
        {
            return waitingKind == "followUpsDone" && reply.Target == waiting.GetProperty("step").GetString()
                ? []
                : ["the plan is not waiting for the follow-up questions to end"];
        }

        // Approvals stay in the planner's terminal for now (ADR-0005); the endpoint never sends one here.
        return [$"the plan is not waiting for {reply.Target}"];
    }
}
