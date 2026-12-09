using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Switchboard.Infrastructure.Codex;

/// <summary>
/// Whether a Codex tool call waits for Simon's decision (Simon, 2026-12-09). Codex logs no approval prompt, but it asks
/// before a command outside its sandbox (<c>sandbox_permissions: "require_escalated"</c>), unless a rule Simon already
/// approved (<c>prefix_rule(pattern=[…], decision="allow")</c> in <c>~/.codex/rules/*.rules</c>) starts every command it
/// chains. Reads only those rule files, each time it is asked, so a rule approved a moment ago counts.
/// </summary>
public sealed partial class CodexApprovals(string rulesFolder)
{
    /// <summary>Simon's own rules: <c>~/.codex/rules</c>.</summary>
    public static CodexApprovals ForUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "rules"));

    /// <summary>What Simon is asked, or null when the call does not wait for him.</summary>
    public string? Request(string? call)
    {
        if (call is null || !Escalated().IsMatch(call)) return null;
        var command = Field(call, "cmd");
        if (command is not null && Approved(command)) return null;
        return Field(call, "justification") is { Length: > 0 } why ? why
            : command is not null ? $"Run outside the sandbox: {command}" : "Run a command outside the sandbox";
    }

    private bool Approved(string command)
    {
        var rules = AllowedPrefixes();
        var commands = Commands(command).Select(Words).Where(words => words.Count > 0).ToList();
        return commands.Count > 0 && commands.All(words => rules.Any(rule => rule.Count <= words.Count
            && rule.Select((choices, i) => choices.Contains(words[i], StringComparer.Ordinal)).All(match => match)));
    }

    /// <summary>
    /// Each allowed rule as its words, every word a list of the alternatives it accepts. A rule is read whole, so its
    /// arguments may come in any order, over several lines, beside others; comment lines are skipped.
    /// </summary>
    private List<List<string[]>> AllowedPrefixes()
    {
        var rules = new List<List<string[]>>();
        try
        {
            if (!Directory.Exists(rulesFolder)) return rules;
            foreach (var file in Directory.EnumerateFiles(rulesFolder, "*.rules"))
            {
                var text = string.Join('\n', File.ReadLines(file).Where(line => !line.TrimStart().StartsWith('#')));
                foreach (Match call in RuleCall().Matches(text))
                {
                    var body = call.Groups["body"].Value;
                    if (Decision().Match(body) is not { Success: true } decision || decision.Groups[1].Value != "allow") continue;
                    if (Pattern().Match(body) is { Success: true } pattern && PatternWords(pattern.Groups[1].Value) is { Count: > 0 } rule) rules.Add(rule);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unreadable rules approve nothing: Simon is asked, which is the safe side.
        }

        return rules;
    }

    /// <summary>A pattern list: each item a word or a list of alternative words. Anything else approves nothing.</summary>
    private static List<string[]>? PatternWords(JsonElement list)
    {
        var words = new List<string[]>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                words.Add([item.GetString()!]);
            }
            else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0
                && item.EnumerateArray().All(choice => choice.ValueKind == JsonValueKind.String))
            {
                words.Add(item.EnumerateArray().Select(choice => choice.GetString()!).ToArray());
            }
            else
            {
                return null;
            }
        }

        return words;
    }

    private static List<string[]> PatternWords(string pattern)
    {
        try
        {
            using var list = JsonDocument.Parse(pattern, new JsonDocumentOptions { AllowTrailingCommas = true });
            return list.RootElement.ValueKind == JsonValueKind.Array ? PatternWords(list.RootElement) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The value of a string field, written as JSON or as a JavaScript object literal, in either kind of quotes.</summary>
    private static string? Field(string call, string name)
    {
        var match = Regex.Match(call, "[\"']?" + name + "[\"']?\\s*:\\s*(?:\"(?<d>(?:[^\"\\\\]|\\\\.)*)\"|'(?<s>(?:[^'\\\\]|\\\\.)*)')");
        if (!match.Success) return null;
        var value = match.Groups["d"].Success ? match.Groups["d"].Value : match.Groups["s"].Value.Replace("\\'", "'").Replace("\"", "\\\"");
        try
        {
            return JsonSerializer.Deserialize<string>($"\"{value}\"");
        }
        catch (JsonException)
        {
            return value;
        }
    }

    /// <summary>
    /// The commands a shell line chains, split as the shell does: at &amp;&amp;, ||, ;, |, &amp; and new lines, but not
    /// inside quotes or after a backslash.
    /// </summary>
    private static List<string> Commands(string line)
    {
        var commands = new List<string>();
        var current = new StringBuilder();
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote is null && c == '\\' && i + 1 < line.Length)
            {
                current.Append(c).Append(line[++i]);
                continue;
            }

            if (quote is { } q)
            {
                if (c == q) quote = null;
                current.Append(c);
            }
            else if (c is '\'' or '"')
            {
                quote = c;
                current.Append(c);
            }
            else if (c is ';' or '|' or '&' or '\n')
            {
                if (i + 1 < line.Length && (c is '|' or '&') && line[i + 1] == c) i++; // && and || are one separator.
                commands.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        commands.Add(current.ToString());
        return commands;
    }

    /// <summary>A command's words, as a shell splits them: quotes group, and are removed.</summary>
    private static List<string> Words(string command)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var inWord = false;
        char? quote = null;
        foreach (var c in command)
        {
            if (quote is { } q)
            {
                if (c == q) quote = null; else word.Append(c);
            }
            else if (c is '\'' or '"')
            {
                quote = c;
                inWord = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inWord) words.Add(word.ToString());
                word.Clear();
                inWord = false;
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }

        if (inWord) words.Add(word.ToString());
        return words;
    }

    [GeneratedRegex("""["']?sandbox_permissions["']?\s*:\s*["']require_escalated["']""")]
    private static partial Regex Escalated();

    // A whole prefix_rule(...) call: quoted strings may hold parentheses.
    [GeneratedRegex(""""prefix_rule\s*\((?<body>(?:"(?:[^"\\]|\\.)*"|[^()"])*)\)"""")]
    private static partial Regex RuleCall();

    [GeneratedRegex(""""\bdecision\s*=\s*"(\w+)"""")]
    private static partial Regex Decision();

    // The pattern list, which may hold one level of alternatives: ["git", ["status", "diff"]].
    [GeneratedRegex(""""\bpattern\s*=\s*(\[(?:"(?:[^"\\]|\\.)*"|\[(?:"(?:[^"\\]|\\.)*"|[^\]"])*\]|[^\[\]"])*\])"""")]
    private static partial Regex Pattern();
}
