using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Switchboard.Domain.Plans;

/// <summary>
/// The stack review rules a schema cannot express (docs/contracts/stack-review.md): the same rules and sentences as
/// stackReviewProblems in .github/scripts/plan-contracts.mjs, checked against the same shared table of cases (APB3).
/// Run after the schema; a review of another shape is a problem, never an exception.
/// </summary>
public static partial class StackReviewRules
{
    /// <summary>The nine layers, in order, with their fixed labels (STACK_LAYERS in the contract).</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> Layers =
    [
        ("language-runtime", "Language and runtime"),
        ("backend", "Backend"),
        ("frontend-mobile", "Frontend or mobile"),
        ("data-storage", "Data and storage"),
        ("hosting-iac", "Hosting and infrastructure (IaC)"),
        ("ci-cd", "CI/CD"),
        ("testing", "Testing"),
        ("identity-security", "Identity and security"),
        ("ai-agents", "AI and agent frameworks"),
    ];

    public static IReadOnlyList<string> Problems(JsonElement review, JsonElement plan, JsonElement output)
    {
        if (ShapeProblem(review, output) is { } shape)
        {
            return [shape];
        }

        var problems = new List<string>();
        if (Text(output, "kind") != "stackReview")
        {
            problems.Add("the stack review output must be of kind stackReview");
        }

        if (Text(output, "step") != "S5")
        {
            problems.Add("the stack review output belongs to S5");
        }

        if (Text(output, "file") != "stack-review.json")
        {
            problems.Add("the stack review output file must be stack-review.json");
        }

        if (HasHidden(review.GetProperty("standard").GetProperty("file").GetString()!))
        {
            problems.Add("/standard/file: holds a hidden or control character");
        }

        var planId = plan.GetProperty("id").GetString();
        var reviewPlan = review.GetProperty("planId").GetString();
        if (reviewPlan != planId)
        {
            problems.Add($"the stack review is for {reviewPlan}, not {planId}");
        }

        var layers = review.GetProperty("layers").EnumerateArray().ToList();
        var order = string.Join(", ", Layers.Select(l => l.Id));
        if (string.Join(", ", layers.Select(l => Text(l, "id"))) != order)
        {
            problems.Add($"layers must be {order}, once each, in that order");
        }

        // Fixed values are compared with the contract, never only with each other (both come from the planner).
        var parts = string.Join(", ", output.GetProperty("parts").EnumerateArray().Select(p => $"{Text(p, "id")}={Text(p, "label")}"));
        if (parts != string.Join(", ", Layers.Select(l => $"{l.Id}={l.Label}")))
        {
            problems.Add("the output parts must be the nine layers with their labels, in order");
        }

        foreach (var layer in layers)
        {
            var id = Text(layer, "id")!;
            if (Layers.FirstOrDefault(l => l.Id == id) is { Label: { } label } && Text(layer, "label") != label)
            {
                problems.Add($"{id}: its label must be \"{label}\"");
            }
        }

        var questions = plan.GetProperty("questions").EnumerateArray().ToList();
        var applicable = new List<string>();
        foreach (var layer in layers)
        {
            var id = Text(layer, "id")!;
            var proposal = Text(layer, "proposal");
            var hasChoice = layer.GetProperty("choice").ValueKind != JsonValueKind.Null;
            var hasAdr = layer.GetProperty("adr").ValueKind != JsonValueKind.Null;
            var inUse = proposal != "notApplicable";
            if (inUse)
            {
                applicable.Add(id);
            }

            if (inUse && layer.GetProperty("alternatives").GetArrayLength() == 0)
            {
                problems.Add($"{id}: keep and change need an alternative");
            }

            // Keep is the standard as it stands; any departure, a narrower choice included, is a change (TCH-05).
            if (proposal == "keep" && hasChoice)
            {
                problems.Add($"{id}: keep is the standard as it stands, so it names no choice");
            }

            if (proposal == "change" && !hasChoice)
            {
                problems.Add($"{id}: a change names its choice");
            }

            if (!inUse && hasChoice)
            {
                problems.Add($"{id}: a layer that is not applicable has no choice");
            }

            if (proposal == "change" && !hasAdr)
            {
                problems.Add($"{id}: a change names its ADR");
            }

            if (proposal != "change" && hasAdr)
            {
                problems.Add($"{id}: only a change names an ADR");
            }

            foreach (var basedOn in layer.GetProperty("basedOn").EnumerateArray().Select(b => b.GetString()!))
            {
                var question = questions.FirstOrDefault(q => Text(q, "id") == basedOn);
                if (question.ValueKind == JsonValueKind.Undefined)
                {
                    problems.Add($"{id}: question {basedOn} is not in the plan");
                }
                else if (Text(question, "status") is not ("answered" or "notApplicable"))
                {
                    problems.Add($"{id}: question {basedOn} is not answered");
                }
            }
        }

        var facts = review.GetProperty("facts").EnumerateArray().ToList();
        for (var index = 0; index < facts.Count; index++)
        {
            var fact = facts[index];
            if (!IsRealDate(Text(fact, "checkedAt")!))
            {
                problems.Add($"/facts/{index}/checkedAt: must be a real date");
            }

            if (SourceProblem(Text(fact, "source")!) is { } sourceProblem)
            {
                problems.Add($"/facts/{index}/source: {sourceProblem}");
            }

            var factLayer = Text(fact, "layer");
            if (!applicable.Contains(factLayer!) && layers.Any(l => Text(l, "id") == factLayer))
            {
                problems.Add($"a fact names {factLayer}, which is not applicable");
            }
        }

        foreach (var id in applicable.Where(id => !facts.Any(f => Text(f, "layer") == id)))
        {
            problems.Add($"{id}: needs a fact checked (TCH-04)");
        }

        return problems;
    }

    /// <summary>Why a fact's source is not a plain https link to the host it shows, or null. Parsed, never only pattern-matched.</summary>
    private static string? SourceProblem(string source)
    {
        if (HasHidden(source))
        {
            return "holds a hidden or control character";
        }

        var shown = ShownHost().Match(source) is { Success: true } match ? match.Groups[1].Value.ToLowerInvariant() : "";

        // A host whose last label is a number (decimal, or hex as 0x...) is an IP address to a URL parser (WHATWG, IPv4):
        // never a source (APB5).
        if (DigitsLabel().IsMatch(shown))
        {
            return "must not be an IP address";
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var url))
        {
            return "is not a URL";
        }

        if (url.Scheme != Uri.UriSchemeHttps)
        {
            return "must be https";
        }

        if (url.UserInfo.Length > 0)
        {
            return "must not hold a user name or password";
        }

        return !HostName().IsMatch(url.Host) || url.Host != shown ? "must open the host it shows" : null;
    }

    /// <summary>Controls, format characters (bidi marks, zero-width characters, the BOM) and line or paragraph separators.</summary>
    private static bool HasHidden(string text) => text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    private static bool IsRealDate(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Why a review or its output does not have the shape the rules read, or null.</summary>
    private static string? ShapeProblem(JsonElement review, JsonElement output)
    {
        if (output.ValueKind != JsonValueKind.Object || !ListOf(output, "parts", p => IsText(p, "id") && IsText(p, "label")))
        {
            return "the stack review output is not shaped as plan-state.schema.json says";
        }

        static bool Layer(JsonElement l) => IsText(l, "id") && IsText(l, "label") && IsText(l, "proposal") && IsTextOrNull(l, "choice")
            && IsTextOrNull(l, "adr") && ListOf(l, "basedOn", b => b.ValueKind == JsonValueKind.String)
            && l.TryGetProperty("alternatives", out var alternatives) && alternatives.ValueKind == JsonValueKind.Array;
        static bool Fact(JsonElement f) => IsText(f, "layer") && IsText(f, "source") && IsText(f, "checkedAt");

        return review.ValueKind == JsonValueKind.Object && IsText(review, "planId")
            && review.TryGetProperty("standard", out var standard) && IsText(standard, "file")
            && ListOf(review, "layers", Layer) && ListOf(review, "facts", Fact)
            ? null
            : "the stack review does not match stack-review.schema.json: check it with the schema first";
    }

    private static bool IsText(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String;

    private static bool IsTextOrNull(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Null;

    private static bool ListOf(JsonElement element, string name, Func<JsonElement, bool> each) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array && list.EnumerateArray().All(each);

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex("^https://([^/?#:]*)", RegexOptions.IgnoreCase)]
    private static partial Regex ShownHost();

    [GeneratedRegex("(^|\\.)(0x[0-9a-f]*|[0-9]+)$")]
    private static partial Regex DigitsLabel();

    [GeneratedRegex("^[a-z0-9-]+(\\.[a-z0-9-]+)+$")]
    private static partial Regex HostName();
}
