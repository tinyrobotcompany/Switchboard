using System.Text;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// Cuts a byte stream into complete lines. Bytes after the last newline wait for the rest of their line, so
/// a line (and a UTF-8 character) split across writes is decoded only once it is whole. A line longer than
/// the limit is not kept in memory: it is returned as <see langword="null"/> once its newline arrives.
/// </summary>
internal sealed class LineSplitter(long maxLineBytes)
{
    private readonly MemoryStream pending = new();
    private bool tooLong;

    /// <summary>
    /// Adds bytes and returns the lines they complete, without line endings; <see langword="null"/> stands for
    /// a line over the limit. Empty lines are dropped.
    /// </summary>
    public IReadOnlyList<string?> Push(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string?>();
        int newline;
        while ((newline = bytes.IndexOf((byte)'\n')) >= 0)
        {
            Keep(bytes[..newline]);
            if (tooLong)
            {
                lines.Add(null);
            }
            else
            {
                AddLine(lines, pending.GetBuffer().AsSpan(0, (int)pending.Length));
            }

            pending.SetLength(0);
            tooLong = false;
            bytes = bytes[(newline + 1)..];
        }

        Keep(bytes);
        return lines;
    }

    private void Keep(ReadOnlySpan<byte> bytes)
    {
        if (tooLong)
        {
            return;
        }

        if (pending.Length + bytes.Length > maxLineBytes)
        {
            tooLong = true;
            pending.SetLength(0);
            pending.Capacity = 0; // Give the memory back at once.
            return;
        }

        pending.Write(bytes);
    }

    private static void AddLine(List<string?> lines, ReadOnlySpan<byte> line)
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
