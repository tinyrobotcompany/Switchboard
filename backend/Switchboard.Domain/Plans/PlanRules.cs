using System.Text.Json;
using System.Text.RegularExpressions;

namespace Switchboard.Domain.Plans;

/// <summary>
/// The rules of plan.json a JSON Schema cannot express (docs/contracts/plan-state.md), as <c>planProblems</c> in
/// .github/scripts/plan-contracts.mjs states them, plus the plan's id being its folder's name. The plan has already
/// matched plan-state.schema.json. Without its workflow, the rules that need the workflow are left out.
/// </summary>
public static partial class PlanRules
{
    private static readonly string[] Started = ["working", "waitingForSimon", "done"];

    /// <summary>Every problem found, empty when the plan is sound.</summary>
    /// <param name="folder">The name of the plan's folder.</param>
    /// <param name="files">The names in the plan's folder.</param>
    public static IReadOnlyList<string> Problems(string folder, JsonElement plan, PlanWorkflow? workflow, IReadOnlyCollection<string> files)
    {
        var problems = new List<string>();
        if (Text(plan, "id") != folder)
        {
            problems.Add("the plan's id is not its folder's name");
        }

        var steps = plan.GetProperty("steps").EnumerateArray().ToList();
        var questions = plan.GetProperty("questions").EnumerateArray().ToList();
        var outputs = plan.GetProperty("outputs").EnumerateArray().ToList();
        if (workflow is not null)
        {
            WorkflowProblems(plan, workflow, steps, questions, problems);
        }

        StepProblems(steps, problems);
        QuestionProblems(questions, problems);
        problems.AddRange(Twice(outputs.Select(o => Text(o, "id")!)).Select(id => $"output {id} appears twice"));
        problems.AddRange(outputs.Select(o => Text(o, "file")!).Where(file => !files.Contains(file)).Select(file => $"output file {file} is missing"));
        var waiting = plan.GetProperty("waitingFor");
        if (waiting.ValueKind == JsonValueKind.Object && waiting.TryGetProperty("approvalRevision", out var opening)
            && PlanReplies.OpeningRevision(plan) is null)
        {
            problems.Add(opening.ValueKind == JsonValueKind.Number && opening.TryGetInt64(out var first)
                && plan.GetProperty("revision").TryGetInt64(out var current) && first > current
                ? "approvalRevision exceeds the plan revision"
                : "approvalRevision must be a nonnegative integer on an approval wait");
        }

        WaitingProblems(waiting, steps, questions, outputs, workflow, problems);
        HistoryProblems(plan, outputs, problems);
        return problems;
    }

    /// <summary>
    /// Recorded outputs in the history (RR2, RR11), and an approval waited on again only on outputs recorded anew since
    /// Simon asked for changes (RR3 to RR5). "Since" is the order of the history, never its times (RR4).
    /// </summary>
    private static void HistoryProblems(JsonElement plan, List<JsonElement> outputs, List<string> problems)
    {
        var history = plan.GetProperty("history").EnumerateArray().ToList();
        var recordings = new List<(int Index, string Output, string Sha256)>();
        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            if (Text(entry, "kind") != "outputRecorded")
            {
                continue;
            }

            var target = Text(entry, "target");
            var match = Text(entry, "by") == "planner" && Text(entry, "source") == "planner" && target is not null && StepId().IsMatch(target) && Text(entry, "text") is { } text
                ? Recorded().Match(text)
                : null;
            if (match is not { Success: true })
            {
                problems.Add($"history[{index}]: outputRecorded needs by planner, source planner, a step as target and \"<output id> sha256 <64 lowercase hex>\" as text");
                continue;
            }

            var output = match.Groups[1].Value;
            if (!outputs.Any(o => Text(o, "id") == output && Text(o, "step") == target))
            {
                problems.Add($"history[{index}]: outputRecorded names {output}, which is not an output of {target}");
                continue;
            }

            recordings.Add((index, output, match.Groups[2].Value));
        }

        var waiting = plan.GetProperty("waitingFor");
        if (waiting.ValueKind != JsonValueKind.Object || Text(waiting, "kind") != "approval")
        {
            return;
        }

        var approval = Text(waiting, "approval");
        var asks = Enumerable.Range(0, history.Count)
            .Where(i => Text(history[i], "kind") == "changesRequested" && Text(history[i], "target") == approval)
            .ToList();
        if (asks.Count == 0)
        {
            return;
        }

        var asked = asks[^1];
        bool RecordedAnew(string? output)
        {
            var latest = recordings.LastOrDefault(r => r.Output == output); // The output as it now is.
            if (latest.Output is null || latest.Index < asked)
            {
                return false;
            }

            // Each version Simon asked to change, in any round (RR14).
            var rejected = asks.Select(a => recordings.LastOrDefault(r => r.Output == output && r.Index < a).Sha256);
            return !rejected.Contains(latest.Sha256);
        }

        // Every output of the step, not only those the wait lists (RR15).
        var step = Text(waiting, "step");
        if (!outputs.Where(o => Text(o, "step") == step).All(o => RecordedAnew(Text(o, "id"))))
        {
            problems.Add($"{approval} waits again after Simon asked for changes, but no output of {Text(waiting, "step")} was recorded since");
        }
    }

    [GeneratedRegex("^S[0-9]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex StepId();

    [GeneratedRegex("^([a-z0-9][a-z0-9-]{0,63}) sha256 ([0-9a-f]{64})\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Recorded();

    private static void WorkflowProblems(JsonElement plan, PlanWorkflow workflow, List<JsonElement> steps, List<JsonElement> questions, List<string> problems)
    {
        var followed = plan.GetProperty("workflow");
        var name = Text(followed, "name");
        var version = PlanWorkflow.TryVersion(followed, out var number) ? number : -1;
        if (name != workflow.Name || version != workflow.Version)
        {
            problems.Add($"the plan follows workflow {name} {version}, not {workflow.Name} {workflow.Version}");
        }

        var expected = string.Join(',', workflow.Steps.Select(s => s.Id));
        if (string.Join(',', steps.Select(s => Text(s, "id"))) != expected)
        {
            problems.Add($"steps must be {expected}, in that order");
        }

        foreach (var question in questions.Where(q => Text(q, "id")!.StartsWith("Q-", StringComparison.Ordinal)))
        {
            if (!workflow.QuestionIds.Contains(Text(question, "id")) || Text(question, "step") != "S3")
            {
                problems.Add($"{Text(question, "id")} is not a base question of S3");
            }
        }

        if (steps.FirstOrDefault(s => Text(s, "id") == "S3") is { ValueKind: JsonValueKind.Object } s3 && Text(s3, "status") == "done")
        {
            foreach (var id in workflow.QuestionIds)
            {
                var status = questions.Where(q => Text(q, "id") == id).Select(q => Text(q, "status")).FirstOrDefault();
                if (status is null)
                {
                    problems.Add($"S3 is done but base question {id} is missing");
                }
                else if (status is not ("answered" or "notApplicable"))
                {
                    problems.Add($"S3 is done but {id} is still {status}");
                }
            }
        }
    }

    private static void StepProblems(List<JsonElement> steps, List<string> problems)
    {
        foreach (var step in steps)
        {
            var notApplicable = Text(step, "status") == "notApplicable";
            if (notApplicable && (Text(step, "notApplicableReason") is null || Text(step, "decidedBy") is null))
            {
                problems.Add($"{Text(step, "id")} needs a reason");
            }

            if (!notApplicable && Text(step, "notApplicableReason") is not null)
            {
                problems.Add($"{Text(step, "id")} has a reason but is not \"not applicable\"");
            }
        }

        // WF-02: the steps not started yet are the last ones. A change approved in A7 may reopen an earlier step.
        var firstNotStarted = steps.FindIndex(s => Text(s, "status") == "notStarted");
        if (firstNotStarted >= 0 && steps.Skip(firstNotStarted + 1).FirstOrDefault(s => Started.Contains(Text(s, "status"))) is { ValueKind: JsonValueKind.Object } later)
        {
            problems.Add($"{Text(later, "id")} has started, but the earlier step {Text(steps[firstNotStarted], "id")} has not");
        }
    }

    private static void QuestionProblems(List<JsonElement> questions, List<string> problems)
    {
        problems.AddRange(Twice(questions.Select(q => Text(q, "id")!)).Select(id => $"question {id} appears twice"));
        foreach (var question in questions)
        {
            var id = Text(question, "id")!;
            if (id.StartsWith("F-", StringComparison.Ordinal) && Text(question, "step") is not ("S4" or "S8"))
            {
                problems.Add($"{id}: follow-up questions belong to S4 or S8");
            }

            var answered = Text(question, "answer") is not null && Text(question, "answeredAt") is not null;
            if (Text(question, "status") == "open" && (Text(question, "answer") is not null || Text(question, "answeredAt") is not null))
            {
                problems.Add($"{id}: an open question has no answer");
            }

            if (Text(question, "status") != "open" && (!answered || Text(question, "source") is null))
            {
                problems.Add($"{id}: an answered question needs its answer and date");
            }
        }
    }

    private static void WaitingProblems(
        JsonElement waiting, List<JsonElement> steps, List<JsonElement> questions, List<JsonElement> outputs, PlanWorkflow? workflow, List<string> problems)
    {
        var waitingStep = waiting.ValueKind == JsonValueKind.Object ? Text(waiting, "step") : null;
        foreach (var step in steps.Where(s => Text(s, "status") == "waitingForSimon" && Text(s, "id") != waitingStep))
        {
            problems.Add(waitingStep is null
                ? $"{Text(step, "id")} is waitingForSimon, but the plan waits for nothing"
                : $"{Text(step, "id")} is waitingForSimon, but the plan waits for {waitingStep}");
        }

        if (waitingStep is null)
        {
            return;
        }

        if (steps.Where(s => Text(s, "id") == waitingStep).Select(s => Text(s, "status")).FirstOrDefault() != "waitingForSimon")
        {
            problems.Add($"{waitingStep} must be waitingForSimon");
        }

        switch (Text(waiting, "kind"))
        {
            case "answers" when waitingStep is not ("S3" or "S4" or "S8"):
                problems.Add("answers are only waited for in S3 or S4, or during S8 setup");
                break;
            case "answers" when !questions.Any(q => Text(q, "step") == waitingStep && Text(q, "status") is "open" or "later"):
                problems.Add($"waiting for answers in {waitingStep}, but it has no open question");
                break;
            case "followUpsDone" when waitingStep != "S4":
                problems.Add("the end of the follow-up questions is only waited for in S4");
                break;
            case "approval":
                var approval = Text(waiting, "approval");
                if (workflow is not null && workflow.Steps.FirstOrDefault(s => s.Id == waitingStep)?.Approval != approval)
                {
                    problems.Add($"{approval} does not close {waitingStep}");
                }

                foreach (var output in waiting.GetProperty("outputs").EnumerateArray().Select(o => o.GetString()))
                {
                    if (!outputs.Any(o => Text(o, "id") == output))
                    {
                        problems.Add($"waiting for unknown output {output}");
                    }
                }

                break;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IEnumerable<string> Twice(IEnumerable<string> ids) =>
        ids.GroupBy(id => id, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key);
}
