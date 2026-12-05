namespace Switchboard.Infrastructure.Terminals;

/// <summary>What a line from a tmux control-mode client means to Switchboard.</summary>
public abstract record ControlModeEvent
{
    private ControlModeEvent()
    {
    }

    /// <summary>Bytes the agent's pane wrote, exactly as written.</summary>
    public sealed record Output(byte[] Data) : ControlModeEvent;

    /// <summary>The reply to a command this client sent, one entry per line.</summary>
    public sealed record Reply(IReadOnlyList<byte[]> Lines, bool Failed) : ControlModeEvent;

    /// <summary>The client was detached, or the session or server ended.</summary>
    public sealed record Exited : ControlModeEvent;
}

/// <summary>
/// Reads tmux control-mode output (ADR-0002) one line at a time, without the newline. <c>%output</c> data has every
/// byte below 32 and the backslash written as <c>\ooo</c>; all other bytes, UTF-8 included, are passed as they are.
/// Replies come between <c>%begin</c> and <c>%end</c> (or <c>%error</c>); their lines are text, even if they look
/// like notifications. Not thread-safe: one parser per client.
/// </summary>
public sealed class ControlModeParser
{
    private static readonly byte[] OutputPrefix = "%output %"u8.ToArray();
    private static readonly byte[] BeginPrefix = "%begin "u8.ToArray();
    private static readonly byte[] EndPrefix = "%end "u8.ToArray();
    private static readonly byte[] ErrorPrefix = "%error "u8.ToArray();
    private static readonly byte[] Exit = "%exit"u8.ToArray();

    private List<byte[]>? reply;
    private bool replyIsOurs;

    // "<time> <number> <flags>" from %begin: only %end or %error with exactly these ends the reply.
    private byte[] replyIdentity = [];

    public ControlModeEvent? ParseLine(ReadOnlySpan<byte> line)
    {
        if (reply is not null)
        {
            return InsideReply(line);
        }

        if (line.StartsWith(BeginPrefix))
        {
            reply = [];
            replyIsOurs = line.EndsWith(" 1"u8);
            replyIdentity = line[BeginPrefix.Length..].ToArray();
            return null;
        }

        if (line.SequenceEqual(Exit) || line.StartsWith("%exit "u8))
        {
            return new ControlModeEvent.Exited();
        }

        return line.StartsWith(OutputPrefix) ? ParseOutput(line[OutputPrefix.Length..]) : null;
    }

    private ControlModeEvent? InsideReply(ReadOnlySpan<byte> line)
    {
        // Reply text, such as a captured screen, may itself start with %end or %error.
        var ended = line.StartsWith(EndPrefix) && line[EndPrefix.Length..].SequenceEqual(replyIdentity);
        var failed = line.StartsWith(ErrorPrefix) && line[ErrorPrefix.Length..].SequenceEqual(replyIdentity);
        if (!ended && !failed)
        {
            reply!.Add(line.ToArray());
            return null;
        }

        var lines = reply!;
        reply = null;
        return replyIsOurs ? new ControlModeEvent.Reply(lines, failed) : null;
    }

    /// <summary>The part after <c>%output %</c>: the pane number, a space, then the escaped data.</summary>
    private static ControlModeEvent.Output? ParseOutput(ReadOnlySpan<byte> rest)
    {
        var space = rest.IndexOf((byte)' ');
        return space < 0 ? null : new ControlModeEvent.Output(Unescape(rest[(space + 1)..]));
    }

    private static byte[] Unescape(ReadOnlySpan<byte> escaped)
    {
        var bytes = new List<byte>(escaped.Length);
        for (var i = 0; i < escaped.Length; i++)
        {
            if (escaped[i] == (byte)'\\' && IsOctal(escaped, i + 1))
            {
                bytes.Add((byte)(((escaped[i + 1] - '0') << 6) | ((escaped[i + 2] - '0') << 3) | (escaped[i + 3] - '0')));
                i += 3;
            }
            else
            {
                bytes.Add(escaped[i]);
            }
        }

        return [.. bytes];
    }

    private static bool IsOctal(ReadOnlySpan<byte> text, int start) =>
        start + 2 < text.Length
        && text[start] is >= (byte)'0' and <= (byte)'3'
        && text[start + 1] is >= (byte)'0' and <= (byte)'7'
        && text[start + 2] is >= (byte)'0' and <= (byte)'7';
}
