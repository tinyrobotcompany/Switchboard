using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Switchboard.Infrastructure.Plans;

/// <summary>
/// Opens a plan output once with the system's own <c>open</c>, never through a link (<c>O_NOFOLLOW</c>) and never waiting
/// (<c>O_NONBLOCK</c>, so a named pipe cannot hang the request), then reads only a plain file, only through that handle,
/// and no further than its limit plus one byte (APB2, APB16, APB19; Simon, 2026-12-17). .NET opens files by path only,
/// following links, so the open itself is native; everything after it uses .NET on the handle.
/// </summary>
[UnsupportedOSPlatform("windows")]
public static unsafe class NoFollowFile
{
    public enum Outcome
    {
        Read,
        Missing,
        NotPlain,
        TooLarge,
        Failed,
    }

    public sealed record Result(Outcome Outcome, byte[]? Bytes);

    private const int NoSuchFile = 2; // ENOENT, the same on macOS and Linux.

    private static readonly delegate* unmanaged<byte*, int, int> Open = Resolve();

    /// <summary>Read-only, no link, no waiting, closed on exec: the flags' values differ by system and processor.</summary>
    private static readonly int Flags = OperatingSystem.IsMacOS()
        ? 0x0004 | 0x0100 | 0x0100_0000 // O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC (macOS, <sys/fcntl.h>)
        : RuntimeInformation.ProcessArchitecture is Architecture.Arm64
            ? 0x0800 | 0x8000 | 0x8_0000 // O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC (Linux arm64, asm-generic/fcntl.h with arm64's own O_NOFOLLOW)
            : 0x0800 | 0x2_0000 | 0x8_0000; // O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC (Linux x86-64)

    /// <param name="afterOpen">Run once the file is open; a test uses it to change the path underneath.</param>
    public static Result Read(string path, long limit, Action? afterOpen = null)
    {
        using var handle = OpenHandle(path, out var refused);
        if (handle is null)
        {
            return new Result(refused, null);
        }

        afterOpen?.Invoke();
        try
        {
            // A folder opens read-only; anything that is not a plain file cannot seek (a pipe, a socket, a terminal).
            if (File.GetAttributes(handle).HasFlag(FileAttributes.Directory))
            {
                return new Result(Outcome.NotPlain, null);
            }

            using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 0);
            if (!stream.CanSeek)
            {
                return new Result(Outcome.NotPlain, null);
            }

            var bytes = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while (bytes.Length <= limit && (read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, limit + 1 - bytes.Length))) > 0)
            {
                bytes.Write(chunk, 0, read);
            }

            return bytes.Length > limit ? new Result(Outcome.TooLarge, null) : new Result(Outcome.Read, bytes.ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new Result(Outcome.Failed, null);
        }
    }

    private static SafeFileHandle? OpenHandle(string path, out Outcome refused)
    {
        var name = System.Text.Encoding.UTF8.GetBytes(path + '\0');
        int descriptor, error;
        fixed (byte* text = name)
        {
            descriptor = Open(text, Flags);
            error = Marshal.GetLastSystemError(); // Read at once, before anything else can change it.
        }

        if (descriptor >= 0)
        {
            refused = Outcome.Read;
            return new SafeFileHandle(descriptor, ownsHandle: true);
        }

        // A link is refused by the system itself (ELOOP, or EMLINK on some systems); whatever else, it is not read.
        refused = error == NoSuchFile ? Outcome.Missing : Outcome.NotPlain;
        return null;
    }

    private static delegate* unmanaged<byte*, int, int> Resolve()
    {
        var library = NativeLibrary.Load(OperatingSystem.IsMacOS() ? "/usr/lib/libSystem.B.dylib" : "libc.so.6");
        return (delegate* unmanaged<byte*, int, int>)NativeLibrary.GetExport(library, "open");
    }
}
