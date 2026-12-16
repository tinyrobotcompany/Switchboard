using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// One followed log file: how far it has been read, the partial last line, and its reader. A dormant file
/// (too old to read when first seen) is not read until it changes, and is then read in full.
/// </summary>
/// <remarks>
/// The file's first bytes are kept. When the file changes, they are read again: if they differ, or the file
/// is shorter than what was read, it is a different file (replaced, or truncated and rewritten), so its
/// session is rebuilt from the start instead of mixing the two. Every read from the start begins by
/// replacing the session with an empty one, so reading a file again never duplicates its events.
/// Known limit: a replacement at least as long as what was read, whose first 4 KB are identical, is taken for
/// the same file. Session log lines carry timestamps, so two different logs do not share their first 4 KB.
/// </remarks>
internal sealed class FollowedFile
{
    private const int ChunkSize = 64 * 1024;
    private const int HeadSize = 4 * 1024;

    private SessionLogFile file;
    private readonly long maxLineBytes;
    private (long Length, DateTime WrittenAt)? lastSeen;
    private LogReader reader;
    private LineSplitter lines;
    private byte[] head = [];
    private long offset;
    private bool cleared; // The session was replaced with an empty one and nothing has been read since.
    private bool identityChecked;
    private bool identityPending;
    // Too old to read when first seen, and not changed or asked for since: when it was written. One reference,
    // swapped whole, so a count on another thread always reads a consistent value without the file's gate.
    private volatile DormantMark? dormant;

    private FollowedFile(SessionLogFile file, long maxLineBytes, (long, DateTime)? dormantAs)
    {
        this.file = file;
        this.maxLineBytes = maxLineBytes;
        lastSeen = dormantAs;
        dormant = dormantAs is { } seen ? new DormantMark(seen.Item2) : null;
        reader = file.NewReader();
        lines = new LineSplitter(maxLineBytes);
    }

    public static FollowedFile Active(SessionLogFile file, long maxLineBytes) => new(file, maxLineBytes, null);

    public static FollowedFile Dormant(SessionLogFile file, long maxLineBytes, long length, DateTime writtenAtUtc) =>
        new(file, maxLineBytes, (length, writtenAtUtc));

    public SessionLogFile File => file;

    /// <summary>Held while the file is read, so a check and a page of older sessions never read it at once.</summary>
    public Lock Gate { get; } = new();

    /// <summary>When a dormant file was last written, or null once it is read.</summary>
    public DateTime? DormantSince => dormant?.WrittenAt;

    /// <summary>
    /// Makes a dormant file read in full at its next catch-up, as Simon asked for it (issue #72). Returns what it
    /// was dormant as, for <see cref="Sleep"/> if that read fails.
    /// </summary>
    public (long Length, DateTime WrittenAt)? Wake()
    {
        var seen = lastSeen;
        dormant = null;
        lastSeen = null;
        return seen;
    }

    /// <summary>Makes a woken file dormant again when nothing of it could be read, so a later page tries it again.</summary>
    public void Sleep((long Length, DateTime WrittenAt)? seen)
    {
        if (offset == 0 && seen is { } before)
        {
            lastSeen = before;
            dormant = new DormantMark(before.WrittenAt);
        }
    }

    /// <summary>Reads what was added since the last call and delivers its events.</summary>
    public void CatchUp(long length, DateTime writtenAtUtc, ISessionEventSink sink, CancellationToken cancellationToken)
    {
        if (offset > 0 && reader.Refresh is { } refresh)
        {
            // What changed beside a file already read, such as a sub-agent's meta file (Codex review of #154).
            ToSink(() =>
            {
                foreach (var sessionEvent in refresh())
                {
                    sink.Receive(sessionEvent);
                }
            });
        }

        if (lastSeen == (length, writtenAtUtc))
        {
            return; // Unchanged, or dormant and still untouched.
        }

        dormant = null; // It changed, so it is read from now on.

        if (offset > 0 && (length < offset || !HeadIsUnchanged()))
        {
            StartOver();
            Clear(sink); // Even when the file is now empty, so its old events go.
        }

        if (length > offset)
        {
            if (offset == 0 && !cleared)
            {
                Clear(sink); // Every read from the start begins with an empty session.
            }

            ReadNewBytes(sink, cancellationToken);
            cleared = false;
            cancellationToken.ThrowIfCancellationRequested(); // A partial read is not marked as seen.
        }

        lastSeen = (length, writtenAtUtc);
    }

    /// <summary>Replaces the session with an empty one now, for a file that returned after being deleted.</summary>
    public void ClearSession(ISessionEventSink sink) => Clear(sink);

    /// <summary>The previous identity was already cleared while waiting for this file's new complete header.</summary>
    public void MarkCleared() => cleared = true;

    /// <summary>Called under Gate before reading Codex events, including history-page reads.</summary>
    public bool NeedsIdentityRefresh(long length, DateTime writtenAtUtc)
    {
        if (identityPending) return true;
        if (lastSeen == (length, writtenAtUtc)) return false;
        return !identityChecked || offset > 0 && (length < offset || !HeadIsUnchanged());
    }

    public void BeginIdentityRefresh(ISessionEventSink sink)
    {
        if (identityPending) return;
        if (!cleared) Clear(sink);
        StartOver();
        lastSeen = null;
        identityPending = true;
    }

    public void SetIdentity(SessionLogFile identified)
    {
        file = identified;
        reader = file.NewReader();
        identityPending = false;
        identityChecked = true;
    }

    private void Clear(ISessionEventSink sink)
    {
        // A sub-agent's file holds that sub-agent only: its session and the other sub-agents stay.
        ToSink(() =>
        {
            if (file.SubAgent is { } agent)
            {
                sink.ReplaceAgent(file.SessionId, agent.AgentId);
            }
            else
            {
                sink.Replace(file.SessionId);
            }
        });
        cleared = true;
    }

    private bool HeadIsUnchanged()
    {
        using var stream = Open();
        var current = new byte[head.Length];
        stream.ReadExactly(current);
        return current.AsSpan().SequenceEqual(head);
    }

    private void StartOver()
    {
        reader = file.NewReader();
        lines = new LineSplitter(maxLineBytes);
        head = [];
        offset = 0;
    }

    private void ReadNewBytes(ISessionEventSink sink, CancellationToken cancellationToken)
    {
        using var stream = Open();
        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[ChunkSize];
        int count;
        while (!cancellationToken.IsCancellationRequested && (count = stream.Read(buffer)) > 0)
        {
            KeepHead(buffer.AsSpan(0, count));
            offset += count;
            foreach (var line in lines.Push(buffer.AsSpan(0, count)))
            {
                Deliver(line, sink);
            }
        }
    }

    private void Deliver(string? line, ISessionEventSink sink) => ToSink(() =>
    {
        var events = line is null
            ? [new SessionEvent(file.SessionId, file.SubAgent?.AgentId, null, "", new UnrecognisedLine("line too long"))]
            : reader.Read(line);
        foreach (var sessionEvent in events)
        {
            sink.Receive(sessionEvent);
        }
    });

    /// <summary>Runs a reader or sink call, so its I/O-shaped errors cannot pass for an unreadable file.</summary>
    private static void ToSink(Action delivery)
    {
        try
        {
            delivery();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Retrying as if the file were unreadable would lose the consumed line or hide the fault.
            throw new DeliveryFailedException(ex);
        }
    }

    private void KeepHead(ReadOnlySpan<byte> read)
    {
        if (head.Length < HeadSize)
        {
            head = [.. head, .. read[..Math.Min(read.Length, HeadSize - head.Length)]];
        }
    }

    private FileStream Open() => new(
        file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);
}

/// <summary>When a dormant file was written, as one value that is replaced, never changed.</summary>
internal sealed record DormantMark(DateTime WrittenAt);

/// <summary>A reader or the sink failed with an I/O-shaped error, which must not pass for an unreadable file.</summary>
internal sealed class DeliveryFailedException(Exception inner) : Exception("Delivering a session event failed.", inner);
