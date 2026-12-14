using System.Text.RegularExpressions;
using Switchboard.Domain.Sessions;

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
        var raw = screen.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var lines = raw.Select(line => line.Trim()).ToList();
        var input = lines.FindLastIndex(line => line.StartsWith('❯') || line.StartsWith('›'));
        for (var i = input - 1; i >= Math.Max(0, input - 4); i--)
        {
            var line = lines[i];
            if (line.Length == 0 || Border().IsMatch(line) || line.StartsWith("└ Tip", StringComparison.Ordinal)
                || RightAligned(raw[i]))
            {
                continue;
            }

            return Working().Match(line) is { Success: true } working ? working.Groups["what"].Value.Trim() : null;
        }

        return null;
    }

    /// <summary>
    /// A notice Claude Code draws on the right, such as "✔ Update installed · restart to apply": it can sit between the
    /// working line and the input box (Simon's screenshot of 2026-12-11), and says nothing about the agent's work.
    /// </summary>
    private static bool RightAligned(string line) => line.Length - line.TrimStart().Length >= RightAlignedIndent;

    /// <summary>How far in a line must start to be a notice drawn on the right rather than the agent's own line.</summary>
    private const int RightAlignedIndent = 20;

    /// <summary>The approval or question the agent's screen waits on, or null when it shows neither.</summary>
    public static ScreenDialog? Dialog(string screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var lines = screen.Replace("\r", "", StringComparison.Ordinal).Split('\n').Select(Unboxed).ToList();
        return Approval(lines) is { } approval
                ? new ScreenDialog(approval, LaunchQuestion().IsMatch(approval) ? AttentionKind.WorkflowLaunchPrompt : AttentionKind.PermissionPrompt)
            : AskedOfSimon(lines) is { } question ? new ScreenDialog(question, AttentionKind.QuestionToSimon)
            : LargeWorkflowNotice(lines) is { } notice ? new ScreenDialog(notice, AttentionKind.LargeWorkflowWarning)
            : null;
    }

    /// <summary>The question the approval dialog asks, or null when the screen shows none.</summary>
    public static string? Question(string screen) =>
        Dialog(screen) is { Kind: AttentionKind.PermissionPrompt or AttentionKind.WorkflowLaunchPrompt } dialog ? dialog.Question : null;

    /// <summary>
    /// Claude Code's notice that a workflow grew past its size guideline ("Large workflow · /workflows to stop", Claude Code
    /// 2.1.341), read only below the input box, where Claude Code draws its notices: the same words in the conversation
    /// above are not the notice.
    /// </summary>
    private static string? LargeWorkflowNotice(List<string> lines)
    {
        var input = lines.FindLastIndex(line => line.TrimStart().StartsWith('❯') || line.TrimStart().StartsWith('›'));
        return input < 0 ? null
            : lines.Skip(input + 1).Select(line => LargeWorkflow().Match(line)).FirstOrDefault(match => match.Success)?.Value;
    }

    /// <summary>
    /// Claude Code's question to Simon (AskUserQuestion): under the input box's border, a tab bar ("Ask · Colour"), the
    /// question and its numbered answers, then only the hint. Its log holds no line for the question until it is answered
    /// (Claude Code 2.1.341, 2026-12-11), so the screen is the only sign that it waits. The answers' text changes as Simon
    /// types one of his own, and while he types a message instead, the input box comes back below the hint "Send or clear
    /// your message to answer": so only the frame is read, not the answers.
    /// </summary>
    private static string? AskedOfSimon(List<string> lines)
    {
        var bar = lines.FindLastIndex(line => AskTabs().IsMatch(line));
        if (bar < 1 || !Border().IsMatch(lines[bar - 1].Trim()))
        {
            return null;
        }

        var first = lines.FindIndex(bar, line => Choice().Match(line) is { Success: true } choice && choice.Groups["number"].Value == "1");
        if (first < 0)
        {
            return null;
        }

        for (var i = first; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Hint().IsMatch(line) || line.Contains("to answer", StringComparison.Ordinal))
            {
                // The dialog's end: below it only the input box with Simon's message may follow.
                var below = lines.Skip(i + 1).FirstOrDefault(rest => !string.IsNullOrWhiteSpace(rest)
                    && (Border().IsMatch(rest.Trim()) || !Hint().IsMatch(rest)));
                return below is null || Border().IsMatch(below.Trim()) ? QuestionAbove(lines, first) : null;
            }

            if (!string.IsNullOrWhiteSpace(line) && !char.IsWhiteSpace(line[0]))
            {
                return null; // The agent wrote more after the question: it was answered.
            }
        }

        return null; // No hint: not the question dialog.
    }

    private static string? Approval(List<string> lines)
    {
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

    /// <summary>The tab bar of Claude Code's question: "Ask · Colour", or "Ask  apt hosting   Versions   Submit".</summary>
    [GeneratedRegex(@"^\s*Ask(\s+·\s+|\s{2,})\S")]
    private static partial Regex AskTabs();

    /// <summary>A line of the input box's border.</summary>
    [GeneratedRegex(@"^[─━]+$")]
    private static partial Regex Border();

    /// <summary>A working line: anything ending in "esc to interrupt", or a spinner waiting for work or doing something "…".</summary>
    [GeneratedRegex(@"^(?:[✻✽✶✳✢·*•]\s+)?(?:(?<what>[^(]+?)\s*\([^)]*esc to interrupt\)|(?<=^[✻✽✶✳✢·*]\s+)(?<what>Waiting for .+|\S+…))$")]
    private static partial Regex Working();

    [GeneratedRegex(@"^Run (a |the |this )?dynamic workflow\b", RegexOptions.IgnoreCase)]
    private static partial Regex LaunchQuestion();

    [GeneratedRegex(@"Large workflow\s+\S\s+/workflows to stop")]
    private static partial Regex LargeWorkflow();

    [GeneratedRegex(@"^(Yes|Allow|Approve)\b")]
    private static partial Regex Agrees();

    /// <summary>
    /// A dialog's hint, such as "esc to cancel" or "ctrl+g to edit script in $EDITOR" (a key, then "to" and what it
    /// does), or its bottom border; "esc to interrupt" is an agent at work, not a dialog.
    /// </summary>
    [GeneratedRegex(@"(enter to (submit|confirm|select)|esc to cancel|^\s*(esc|enter|tab|space|(ctrl|shift|alt)\+\S+(\s\S)?)\s+to\s+(?!interrupt)\w|^\s*[╰└─]+[─╯┘]*\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex Hint();

    [GeneratedRegex(@"^Reason:\s*")]
    private static partial Regex ReasonLabel();
}
