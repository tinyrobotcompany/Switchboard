using System.Text.RegularExpressions;

namespace Switchboard.Domain.Sessions;

/// <summary>
/// The return format every agent ends its work with (Simon's CLAUDE.md; PRD OBS-05, issue #33): one line per field,
/// starting with <c>AGENT:</c>. Fields are read word for word; a field may run over several lines. Nothing is guessed:
/// a report without some of the fields is kept as it is and flagged partial.
/// </summary>
public static partial class ReturnFormat
{
    public static readonly IReadOnlyList<string> FieldNames =
    [
        "AGENT", "Baseline SHA / worktree", "PR(s)", "Diff size vs main", "Changes", "Tests and evidence",
        "Unresolved findings", "Cross-component requests", "Risks and readiness", "Questions for AiC",
    ];

    /// <summary>A report has at least this many fields, so a sentence such as "AGENT: tests" is not one.</summary>
    private const int FewestFields = 3;

    /// <summary>The reports in a text, in order; none when it holds none.</summary>
    public static IReadOnlyList<IReadOnlyList<ReportField>> ReportsIn(string text) => ReportsIn(text, FieldOf);

    /// <summary>Reads a line as a field; the tests pass a reader that times out.</summary>
    internal static Match FieldOf(string line) => FieldLine().Match(line);

    internal static IReadOnlyList<IReadOnlyList<ReportField>> ReportsIn(string text, Func<string, Match> fieldOf)
    {
        var reports = new List<IReadOnlyList<ReportField>>();
        List<(string Name, List<string> Lines)>? report = null;

        void End()
        {
            if (report is { Count: >= FewestFields } && !IsPlaceholder(report[0].Lines))
            {
                reports.Add([.. report.Select(field => new ReportField(field.Name, ValueOf(field.Lines)))]);
            }

            report = null;
        }

        foreach (var line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                End(); // A code block holding a report ends with it.
                continue;
            }

            Match field;
            try
            {
                field = fieldOf(line);
            }
            catch (RegexMatchTimeoutException)
            {
                field = Match.Empty; // A line too tangled to check in time is plain text; the rest is still read.
            }

            if (field.Success && field.Groups["name"].Value == "AGENT")
            {
                End();
                report = [];
            }

            if (report is null)
            {
                continue;
            }

            if (field.Success)
            {
                report.Add((NameOf(field.Groups["name"].Value), [field.Groups["value"].Value]));
            }
            else
            {
                report[^1].Lines.Add(line);
            }
        }

        End();
        return reports;
    }

    /// <summary>The field a written name stands for: "Diff size" alone is the diff size vs main.</summary>
    private static string NameOf(string written) => written == "Diff size" ? "Diff size vs main" : written;

    /// <summary>Whether a report lacks some of the return format's fields.</summary>
    public static bool IsPartial(IReadOnlyList<ReportField> fields) =>
        FieldNames.Any(name => !fields.Any(field => field.Name == name));

    /// <summary>A field's lines as one value, without the blank lines around it.</summary>
    private static string ValueOf(List<string> lines)
    {
        var first = lines.FindIndex(line => !string.IsNullOrWhiteSpace(line));
        var last = lines.FindLastIndex(line => !string.IsNullOrWhiteSpace(line));
        return first < 0 ? "" : string.Join('\n', lines[first..(last + 1)]).TrimEnd();
    }

    /// <summary>The format itself, quoted with its placeholders ("AGENT: &lt;name&gt;"), is not a report.</summary>
    private static bool IsPlaceholder(List<string> agent) => ValueOf(agent) is ['<', .., '>'];

    // A field's name, perhaps in bold, then a colon and its value on the same line. Words after the name: after a comma,
    // in brackets, or starting with "vs" or "since" ("PR(s), merge order:", "Diff size vs base:"), are kept as
    // the start of the value.
    [GeneratedRegex(
        @"^\s*(?:\*\*)?(?<name>AGENT|Baseline SHA / worktree|PR\(s\)|Diff size(?: vs main)?|Changes|Tests and evidence"
            + @"|Unresolved findings|Cross-component requests|Risks and readiness|Questions for AiC)(?:\*\*)?"
            + @"(?::(?:\*\*)?[ \t]*(?<value>.*?)|(?:,[ \t]*|[ \t]+(?=\(|(?:vs|since)\b))(?<value>[^:\n]{1,80}:.*?))\s*$",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex FieldLine();
}
