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
        var commands = Chain().Split(command).Select(Words).Where(words => words.Count > 0).ToList();
        return commands.Count > 0 && commands.All(words => rules.Any(rule => rule.Length <= words.Count && rule.SequenceEqual(words.Take(rule.Length))));
    }

    private List<string[]> AllowedPrefixes()
    {
        var rules = new List<string[]>();
        try
        {
            if (!Directory.Exists(rulesFolder)) return rules;
            foreach (var file in Directory.EnumerateFiles(rulesFolder, "*.rules"))
            {
                foreach (Match rule in Rule().Matches(File.ReadAllText(file)))
                {
                    if (rule.Groups["decision"].Value != "allow") continue;
                    try
                    {
                        if (JsonSerializer.Deserialize<string[]>(rule.Groups["pattern"].Value) is { Length: > 0 } pattern) rules.Add(pattern);
                    }
                    catch (JsonException)
                    {
                        // A pattern that is not a plain list of words approves nothing.
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unreadable rules approve nothing: Simon is asked, which is the safe side.
        }

        return rules;
    }

    /// <summary>The value of a string field, written as JSON or as a JavaScript object literal.</summary>
    private static string? Field(string call, string name)
    {
        var match = Regex.Match(call, "[\"']?" + name + "[\"']?\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (!match.Success) return null;
        try
        {
            return JsonSerializer.Deserialize<string>($"\"{match.Groups[1].Value}\"");
        }
        catch (JsonException)
        {
            return match.Groups[1].Value;
        }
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

    [GeneratedRegex("""&&|\|\||[;|\n]""")]
    private static partial Regex Chain();

    [GeneratedRegex(""""prefix_rule\(\s*pattern\s*=\s*(?<pattern>\[[^\]]*\])\s*,\s*decision\s*=\s*"(?<decision>\w+)"""")]
    private static partial Regex Rule();
}
