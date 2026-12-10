using System.Text.RegularExpressions;

namespace Switchboard.Application.Terminals;

/// <summary>
/// Reads an approval dialog from an agent's screen (ADR-0008). Claude Code and Codex draw every approval the same way
/// at the bottom of the screen: a question, then numbered choices whose first one agrees ("Yes…", "Allow…"), one of them
/// marked as selected, and below them at most a hint such as "esc to cancel". Codex logs no approval at all, so this is
/// the only sure sign of one (Simon, 2026-12-10).
/// </summary>
public static partial class AgentScreen
{
    /// <summary>How far above the choices the question may be, in lines.</summary>
    private const int QuestionReach = 30;

    /// <summary>What the agent shows it is doing just above its input box, or null when it waits for a message.</summary>
    /// <remarks>
    /// Claude Code shows a spinner line ("✶ Pondering… (2m 3s · esc to interrupt)", "✻ Waiting for 1 dynamic workflow
    /// to finish") and Codex a working line ("• Working (4m 35s • esc to interrupt)"), just above the input box, for as
    /// long as the agent works, background work included (Simon, 2026-12-10). Its timer is left out, so it reads the same
    /// from one second to the next.
    /// </remarks>
    public static string? Activity(string screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var lines = screen.Replace("\r", "", StringComparison.Ordinal).Split('\n').Select(line => line.Trim()).ToList();
        var input = lines.FindLastIndex(line => line.StartsWith('❯') || line.StartsWith('›'));
        for (var i = input - 1; i >= Math.Max(0, input - 4); i--)
        {
            var line = lines[i];
            if (line.Length == 0 || Border().IsMatch(line) || line.StartsWith("└ Tip", StringComparison.Ordinal))
            {
                continue;
            }

            return Working().Match(line) is { Success: true } working ? working.Groups["what"].Value.Trim() : null;
        }

        return null;
    }

    /// <summary>The question the dialog asks, or null when the screen shows none.</summary>
    public static string? Question(string screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var lines = screen.Replace("\r", "", StringComparison.Ordinal).Split('\n').Select(Unboxed).ToList();
        var first = lines.FindLastIndex(line => Choice().Match(line) is { Success: true } choice
            && choice.Groups["number"].Value == "1" && Agrees().IsMatch(choice.Groups["text"].Value));
        if (first < 0 || !DialogEndsTheScreen(lines, first, out var selected) || !selected)
        {
            return null;
        }

        return QuestionAbove(lines, first);
    }

    /// <summary>Below the first choice come only more choices, their wrapped lines, blank lines and the dialog's hint.</summary>
    private static bool DialogEndsTheScreen(List<string> lines, int first, out bool selected)
    {
        selected = false;
        var inChoice = false;
        for (var i = first; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Choice().Match(line) is { Success: true } choice)
            {
                selected |= choice.Groups["mark"].Success;
                inChoice = true;
            }
            else if (string.IsNullOrWhiteSpace(line))
            {
                inChoice = false;
            }
            else if (inChoice && char.IsWhiteSpace(line[0]))
            {
                // A long choice wrapped onto the next line.
            }
            else if (!Hint().IsMatch(line))
            {
                return false; // The agent wrote more after the dialog: it was answered.
            }
        }

        return true;
    }

    /// <summary>The nearest line above the choices ending in "?", with the lines it wrapped from, without a "Reason:" label.</summary>
    private static string? QuestionAbove(List<string> lines, int first)
    {
        for (var i = first - 1; i >= Math.Max(0, first - QuestionReach); i--)
        {
            if (!lines[i].TrimEnd().EndsWith('?'))
            {
                continue;
            }

            var start = i;
            // A sentence wrapped onto this line goes on in lower case; a line above it that is not blank is something else.
            while (start > 0 && !string.IsNullOrWhiteSpace(lines[start - 1]) && lines[start].TrimStart() is [var letter, ..] && char.IsLower(letter))
            {
                start--;
            }

            var question = string.Join(' ', lines[start..(i + 1)].Select(line => line.Trim()));
            return ReasonLabel().Replace(question, "");
        }

        return null;
    }

    /// <summary>The line without the side borders of a boxed dialog.</summary>
    private static string Unboxed(string line)
    {
        var text = line.TrimEnd();
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith('│'))
        {
            text = trimmed[1..];
            text = text.EndsWith('│') ? text[..^1].TrimEnd() : text;
        }

        return text;
    }

    [GeneratedRegex(@"^\s*(?<mark>[›❯>]\s*)?(?<number>\d+)\.\s+(?<text>\S.*)$")]
    private static partial Regex Choice();

    /// <summary>A line of the input box's border.</summary>
    [GeneratedRegex(@"^[─━]+$")]
    private static partial Regex Border();

    /// <summary>A working line: anything ending in "esc to interrupt", or a spinner waiting for work or doing something "…".</summary>
    [GeneratedRegex(@"^(?:[✻✽✶✳✢·*•]\s+)?(?:(?<what>[^(]+?)\s*\([^)]*esc to interrupt\)|(?<=^[✻✽✶✳✢·*]\s+)(?<what>Waiting for .+|\S+…))$")]
    private static partial Regex Working();

    [GeneratedRegex(@"^(Yes|Allow|Approve)\b")]
    private static partial Regex Agrees();

    /// <summary>A dialog's hint or its bottom border; "esc to interrupt" is an agent at work, not a dialog.</summary>
    [GeneratedRegex(@"(enter to (submit|confirm|select)|esc to cancel|^\s*[╰└─]+[─╯┘]*\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex Hint();

    [GeneratedRegex(@"^Reason:\s*")]
    private static partial Regex ReasonLabel();
}
