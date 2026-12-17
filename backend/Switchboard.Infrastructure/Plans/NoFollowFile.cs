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
public static partial class NoFollowFile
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

    /// <summary>The name this class imports the C library by; the resolver below maps it to the system's own.</summary>
    private const string CLibrary = "switchboard-libc";

    private static readonly string SystemLibrary = OperatingSystem.IsMacOS() ? "/usr/lib/libSystem.B.dylib" : "libc.so.6";

    /// <summary>The system's open, checked when first needed: 0 when its C library cannot be loaded (a system without glibc).</summary>
    private static readonly Lazy<nint> Open = new(() =>
    {
        var open = OpenFunction(SystemLibrary);
        if (open != 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(NoFollowFile).Assembly, (name, _, _) =>
                name == CLibrary && NativeLibrary.TryLoad(SystemLibrary, out var library) ? library : 0);
        }

        return open;
    });

    /// <summary>open(2), with errno captured at the moment of the call, before the runtime can change it.</summary>
    [LibraryImport(CLibrary, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int OpenNative(string path, int flags);

    private static readonly int? Flags = FlagsFor(
        OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "other", RuntimeInformation.ProcessArchitecture);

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

    /// <summary>
    /// Read-only, no link, no waiting, closed on exec (O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC), for the systems whose values
    /// are known: they differ by system and processor, so any other gets null and nothing is opened, never a guess.
    /// </summary>
    internal static int? FlagsFor(string system, Architecture processor) => (system, processor) switch
    {
        ("macos", Architecture.X64 or Architecture.Arm64) => 0x0004 | 0x0100 | 0x0100_0000, // <sys/fcntl.h>
        ("linux", Architecture.X64) => 0x0800 | 0x2_0000 | 0x8_0000, // asm-generic/fcntl.h
        ("linux", Architecture.Arm64) => 0x0800 | 0x8000 | 0x8_0000, // arm64's own O_NOFOLLOW (arch/arm64/include/uapi/asm/fcntl.h)
        _ => null,
    };

    /// <summary>The address of <c>open</c> in that library, or 0 when it cannot be loaded.</summary>
    internal static nint OpenFunction(string library) =>
        NativeLibrary.TryLoad(library, out var handle) && NativeLibrary.TryGetExport(handle, "open", out var open) ? open : 0;

    private static SafeFileHandle? OpenHandle(string path, out Outcome refused)
    {
        if (Flags is not { } flags || Open.Value == 0)
        {
            refused = Outcome.Failed; // A system whose values are not known, or without its C library: never read.
            return null;
        }

        var descriptor = OpenNative(path, flags);
        var error = Marshal.GetLastPInvokeError();

        if (descriptor >= 0)
        {
            refused = Outcome.Read;
            return new SafeFileHandle(descriptor, ownsHandle: true);
        }

        // A link is refused by the system itself (ELOOP, or EMLINK on some systems); whatever else, it is not read.
        refused = error == NoSuchFile ? Outcome.Missing : Outcome.NotPlain;
        return null;
    }
}
