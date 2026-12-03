using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// One followed log file: how far it has been read, the partial last line, and its reader. A dormant file
/// (too old to read at start-up) is not read until it changes, and is then read in full.
/// </summary>
internal sealed class FollowedFile
{
    private const int ChunkSize = 64 * 1024;

    private readonly SessionLogFile file;
    private (long Length, DateTime WrittenAt)? dormantAs;
    private Func<string, IReadOnlyList<SessionEvent>> reader;
    private LineSplitter lines = new();
    private long offset;

    private FollowedFile(SessionLogFile file, (long, DateTime)? dormantAs)
    {
        this.file = file;
        this.dormantAs = dormantAs;
        reader = file.NewReader();
    }

    public static FollowedFile Active(SessionLogFile file) => new(file, null);

    public static FollowedFile Dormant(SessionLogFile file, long length, DateTime writtenAtUtc) => new(file, (length, writtenAtUtc));

    /// <summary>
    /// Reads what was added since the last call and delivers its events. A file shorter than what was
    /// already read was truncated or replaced, so its session is rebuilt from the start.
    /// </summary>
    public void CatchUp(long length, DateTime writtenAtUtc, ISessionEventSink sink, CancellationToken cancellationToken)
    {
        if (dormantAs is { } seen)
        {
            if (seen == (length, writtenAtUtc))
            {
                return;
            }

            dormantAs = null;
        }

        if (length < offset)
        {
            sink.Replace(file.SessionId);
            reader = file.NewReader();
            lines = new LineSplitter();
            offset = 0;
        }

        if (length > offset)
        {
            ReadNewBytes(sink, cancellationToken);
        }
    }

    private void ReadNewBytes(ISessionEventSink sink, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);
        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[ChunkSize];
        int count;
        while (!cancellationToken.IsCancellationRequested && (count = stream.Read(buffer)) > 0)
        {
            offset += count;
            foreach (var line in lines.Push(buffer.AsSpan(0, count)))
            {
                foreach (var sessionEvent in reader(line))
                {
                    sink.Receive(sessionEvent);
                }
            }
        }
    }
}
