using System.Text.Json;

namespace Switchboard.Domain.Plans;

/// <summary>One reply from Simon, as the Plan tab sends it (contract "Replies").</summary>
/// <remarks><paramref name="Issues"/>: only for <c>approveBatch</c>, the issues approved at A6 in Simon's order (BA15).</remarks>
public sealed record PlanReply(string PlanId, long Revision, string Kind, string Target, string? Text, PlanReplyPart? Part = null, IReadOnlyList<long>? Issues = null);

/// <summary>The output and part a comment is about (contract "Replies").</summary>
public sealed record PlanReplyPart(string Output, string Id);

/// <summary>
/// Whether a reply may act on the plan as it now stands (PIX-09, contract "Replies"): the same rules and sentences as
/// replyProblems in .github/scripts/plan-contracts.mjs, checked against the same shared table of cases.
/// </summary>
public static class PlanReplies
{
    /// <summary>BA15: the most issues one A6 approval holds, and the largest issue number a run start takes (FR2).</summary>
    public const int MaxBatch = 20;

    public const long MaxIssue = 999_999_999;

    /// <summary>
    /// BA1: the plan waits for A6 at S11 under workflow standard 4 or later, which lists A6 for S11, so A6 is given by
    /// approving a batch (agreed with plan mode on #244). Under any other workflow A6 stays as it was.
    /// </summary>
    public static bool ApprovesBatch(JsonElement plan, PlanWorkflow? workflow)
    {
        var waiting = plan.GetProperty("waitingFor");
        var standard4 = workflow is null
            ? RecordsStandard4(plan) // The copy cannot be read: the plan's own record decides, so it never fails open.
            : workflow is { Name: "standard", Version: >= 4 } && workflow.Approvals.Any(approval => approval is { Id: "A6", Step: "S11" });
        return standard4
            && waiting.ValueKind == JsonValueKind.Object && waiting.GetProperty("kind").GetString() == "approval"
            && waiting.GetProperty("approval").GetString() == "A6" && waiting.GetProperty("step").GetString() == "S11"
            && plan.GetProperty("steps").EnumerateArray().Any(step => step.GetProperty("id").GetString() == "S11" && step.GetProperty("status").GetString() == "waitingForSimon");
    }

    private static bool RecordsStandard4(JsonElement plan) =>
        plan.TryGetProperty("workflow", out var recorded) && recorded.ValueKind == JsonValueKind.Object
        && recorded.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == "standard"
        && recorded.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number
        && version.TryGetInt64(out var number) && number >= 4;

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
            && reply.Kind is "approve" or "requestChanges" or "comment" or "approveBatch";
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

        // BA15: a batch is approved only at A6 (agreed with plan mode on #244).
        if (reply.Kind == "approveBatch" && reply.Target != "A6")
        {
            return ["approveBatch is only for A6"];
        }

        // Approvals are given only in the Plan tab (Simon, 2026-12-17; APB7, APB8).
        if (waitingKind != "approval" || waiting.GetProperty("approval").GetString() != reply.Target)
        {
            return [$"the plan is not waiting for {reply.Target}"];
        }

        if (reply.Kind == "approveBatch")
        {
            return BatchProblems(reply.Issues ?? []);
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

    /// <summary>BA15: 1 to 20 issues, each once, each a whole number from 1 to 999999999.</summary>
    private static IReadOnlyList<string> BatchProblems(IReadOnlyList<long> issues)
    {
        if (issues.Count is 0 or > MaxBatch)
        {
            return ["a batch holds 1 to 20 issues"];
        }

        if (issues.Any(issue => issue is < 1 or > MaxIssue))
        {
            return ["an issue number is a whole number from 1 to 999999999"];
        }

        var seen = new HashSet<long>();
        return issues.FirstOrDefault(issue => !seen.Add(issue)) is var twice and > 0 ? [$"#{twice} is in the batch twice"] : [];
    }
}
