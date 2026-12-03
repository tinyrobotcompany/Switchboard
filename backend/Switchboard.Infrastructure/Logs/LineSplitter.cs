using System.Text;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// Cuts a byte stream into complete lines. Bytes after the last newline wait for the rest of their line, so
/// a line (and a UTF-8 character) split across writes is decoded only once it is whole.
/// </summary>
internal sealed class LineSplitter
{
    private readonly MemoryStream pending = new();

    /// <summary>Adds bytes and returns the lines they complete, without line endings. Empty lines are dropped.</summary>
    public IReadOnlyList<string> Push(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string>();
        int newline;
        while ((newline = bytes.IndexOf((byte)'\n')) >= 0)
        {
            if (pending.Length == 0)
            {
                AddLine(lines, bytes[..newline]);
            }
            else
            {
                pending.Write(bytes[..newline]);
                AddLine(lines, pending.GetBuffer().AsSpan(0, (int)pending.Length));
                pending.SetLength(0);
            }

            bytes = bytes[(newline + 1)..];
        }

        pending.Write(bytes);
        return lines;
    }

    private static void AddLine(List<string> lines, ReadOnlySpan<byte> line)
    {
        if (line.EndsWith("\r"u8))
        {
            line = line[..^1];
        }

        if (!line.IsEmpty)
        {
            lines.Add(Encoding.UTF8.GetString(line));
        }
    }
}
