using System.Text.Json;

namespace Switchboard.Domain.Plans;

/// <summary>One reply from Simon, as the Plan tab sends it (contract "Replies").</summary>
public sealed record PlanReply(string PlanId, long Revision, string Kind, string Target, string? Text, PlanReplyPart? Part = null);

/// <summary>The output and part a comment is about (contract "Replies").</summary>
public sealed record PlanReplyPart(string Output, string Id);

/// <summary>
/// Whether a reply may act on the plan as it now stands (PIX-09, contract "Replies"): the same rules and sentences as
/// replyProblems in .github/scripts/plan-contracts.mjs, checked against the same shared table of cases.
/// </summary>
public static class PlanReplies
{
    /// <summary>One decision file per approval wait, even when comments advance the plan revision.</summary>
    public static long ReplyRevision(JsonElement plan)
    {
        return OpeningRevision(plan) ?? plan.GetProperty("revision").GetInt64();
    }

    internal static long? OpeningRevision(JsonElement plan)
    {
        var waiting = plan.GetProperty("waitingFor");
        return waiting.ValueKind == JsonValueKind.Object && waiting.GetProperty("kind").GetString() == "approval"
            && waiting.TryGetProperty("approvalRevision", out var opening) && opening.ValueKind == JsonValueKind.Number
            && opening.TryGetInt64(out var first) && first >= 0
            && plan.GetProperty("revision").TryGetInt64(out var current) && first <= current
            ? first : null;
    }

    public static IReadOnlyList<string> Problems(PlanReply reply, JsonElement plan)
    {
        if (reply.PlanId != plan.GetProperty("id").GetString())
        {
            return ["the reply is for another plan"];
        }

        var waiting = plan.GetProperty("waitingFor");
        var waitingKind = waiting.ValueKind == JsonValueKind.Object ? waiting.GetProperty("kind").GetString() : null;
        if (reply.Target == "A4")
        {
            return ["Review repository setup on GitHub. Only Simon’s merge completes A4."];
        }

        if (reply is { Target: "A3", Kind: "approve" } && !plan.GetProperty("repository").GetProperty("isNew").GetBoolean())
        {
            return ["Merge the documentation PR to approve A3."];
        }

        var current = plan.GetProperty("revision").GetInt64();
        var sameApproval = waitingKind == "approval" && waiting.GetProperty("approval").GetString() == reply.Target
            && reply.Kind is "approve" or "requestChanges" or "comment";
        if (reply.Revision < (sameApproval ? ReplyRevision(plan) : current) || reply.Revision > current)
        {
            return ["the plan has moved on: reload it"];
        }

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

        // Approvals are given only in the Plan tab (Simon, 2026-12-17; APB7, APB8).
        if (waitingKind != "approval" || waiting.GetProperty("approval").GetString() != reply.Target)
        {
            return [$"the plan is not waiting for {reply.Target}"];
        }

        if (reply.Part is { } part)
        {
            var output = plan.GetProperty("outputs").EnumerateArray().FirstOrDefault(o => o.GetProperty("id").GetString() == part.Output);
            if (output.ValueKind == JsonValueKind.Undefined)
            {
                return [$"there is no output {part.Output}"];
            }

            if (!waiting.GetProperty("outputs").EnumerateArray().Any(o => o.GetString() == part.Output))
            {
                return [$"{reply.Target} is not for output {part.Output}"];
            }

            if (!output.GetProperty("parts").EnumerateArray().Any(p => p.GetProperty("id").GetString() == part.Id))
            {
                return [$"there is no part {part.Id} in {part.Output}"];
            }
        }

        return [];
    }
}
