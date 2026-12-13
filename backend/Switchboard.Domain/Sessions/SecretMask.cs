using System.Text.RegularExpressions;

namespace Switchboard.Domain.Sessions;

/// <summary>
/// Hides secrets in text read from agents' logs before Switchboard shows it (issue #108), so a screen share or a
/// glance over the shoulder never shows a key. The logs themselves are never changed. It hides provider keys
/// (OpenAI, Anthropic, GitHub, AWS, Azure), JWTs, bearer tokens, private key blocks and the values of
/// <c>password=</c> / <c>secret:</c> style assignments, and leaves ordinary text alone.
/// </summary>
public static partial class SecretMask
{
    public const string Hidden = "[hidden]";

    private const string Edge = "(?<![A-Za-z0-9_-])";

    public static string? Hide(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        try
        {
            var hidden = PrivateKeyBlock().Replace(text, Hidden);
            hidden = ProviderKey().Replace(hidden, Hidden);
            hidden = BearerToken().Replace(hidden, match => $"{match.Groups["scheme"].Value} {Hidden}");
            return Assignment().Replace(hidden, HideAssignedValue);
        }
        catch (RegexMatchTimeoutException)
        {
            return Hidden; // Text too tangled to check in time is not shown at all.
        }
    }

    /// <summary>
    /// Hides an assigned value only when it looks like a key: letters and digits, made only of the characters keys
    /// use. Code (<c>Secrets.Read(name)</c>), references (<c>$NAME</c>, <c>${{ secrets.NAME }}</c>), paths, numbers,
    /// words such as <c>read-only</c> and values already hidden are left alone, as real logs show they are common.
    /// </summary>
    private static string HideAssignedValue(Match match)
    {
        var value = match.Groups["value"].Value;
        var plain = value[0] == '/'
            || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '+' or '/' or '=' or '.' or '~')
            || !value.Any(char.IsAsciiDigit)
            || !value.Any(char.IsAsciiLetter);
        return plain ? match.Value : match.Value[..(match.Groups["value"].Index - match.Index)] + Hidden;
    }

    [GeneratedRegex(
        @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----(?:[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----|[\s\S]*)",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex PrivateKeyBlock();

    [GeneratedRegex(
        Edge + @"(?:sk-(?:ant-|proj-)?[A-Za-z0-9_-]{20,}"
            + @"|gh[pousr]_[A-Za-z0-9]{36,}"
            + @"|github_pat_[A-Za-z0-9_]{22,}"
            + @"|(?:AKIA|ASIA)[A-Z0-9]{16}(?![A-Za-z0-9])"
            + @"|[A-Za-z0-9_~.-]{3}\dQ~[A-Za-z0-9_~.-]{31,34}"
            + @"|eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,})",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex ProviderKey();

    // The token must hold a digit, so prose such as "bearer authentication" is left alone.
    [GeneratedRegex(
        @"\b(?<scheme>(?i:bearer))\s+(?=[A-Za-z._~+/=-]*\d)[A-Za-z0-9._~+/-]{16,}=*",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex BearerToken();

    // A name ending in a secret word, then = or :, then the value, which may be quoted.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_.-])[A-Za-z0-9_.-]*(?i:password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key"
            + @"|account[_-]?key|private[_-]?key|connection[_-]?string|credentials?)"
            + @"[""']?\s*[:=]\s*[""']?(?<value>[^\s""'&;,]{6,})",
        RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex Assignment();
}

/// <summary>The texts the browser is shown, with their secrets hidden (issue #108).</summary>
internal static class Shown
{
    public static string Text(string text) => SecretMask.Hide(text)!;

    public static CurrentTool? Of(CurrentTool? tool) => tool is null ? null : tool with { Summary = Text(tool.Summary) };

    public static LastMessage? Of(LastMessage? message) => message is null ? null : message with { Text = Text(message.Text) };

    public static Attention? Of(Attention? attention) =>
        attention is null ? null : attention with { Detail = SecretMask.Hide(attention.Detail) };

    public static RecentMessage Of(RecentMessage message) => message with { Text = Text(message.Text) };

    public static Report Of(Report report) =>
        report with { Fields = [.. report.Fields.Select(field => new ReportField(field.Name, Text(field.Value)))] };

    public static UnrecognisedEntry Of(UnrecognisedEntry entry) => entry with { Raw = Text(entry.Raw) };
}
