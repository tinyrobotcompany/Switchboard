using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;

namespace Switchboard.Api.Terminals;

/// <summary>
/// A file dropped on an agent's terminal (Simon: images on 2026-12-11, any file with its own name on 2026-12-14, issue
/// #162; ADR-0004). A native terminal types the dropped file's path; a web page is never told where a dropped file
/// lives, only what it holds and its name. So the page sends the file here (<c>POST /api/drops?name=…</c>), Switchboard
/// keeps it as <c>~/.switchboard/drops/&lt;random folder&gt;/&lt;name&gt;</c> (owner-only, never runnable) and answers
/// with its path, which the page pastes into the terminal. Switchboard never opens or runs it. The guard has already
/// checked Host, Origin and the session cookie.
/// </summary>
public static class DroppedFiles
{
    /// <summary>The largest file kept. Claude Code itself shrinks images it sends, so photos fit easily.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    /// <summary>How long a dropped file is kept: long enough for the agent to read it, short enough not to pile up.</summary>
    private static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    /// <summary>The longest name kept, in UTF-8 bytes: well under the 255 a macOS or Linux file name may hold.</summary>
    private const int MaxNameBytes = 200;

    /// <summary>The name of a file dropped without a usable name of its own.</summary>
    private const string NoName = "dropped-file";

    private const string TooLarge = "Files over 20 MB cannot be dropped on an agent.";
    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void MapDrops(this WebApplication app)
    {
        app.MapPost("/api/drops", DropAsync);
    }

    private static async Task<IResult> DropAsync(
        HttpContext context, string? name, IOptions<LocalServerOptions> options, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Switchboard keeps dropped files with Unix file modes.");
        }

        if (context.Request.ContentLength > MaxBytes)
        {
            return Error(StatusCodes.Status413RequestEntityTooLarge, TooLarge);
        }

        var file = await ReadAsync(context.Request.Body, cancellationToken);
        if (file is null)
        {
            return Error(StatusCodes.Status413RequestEntityTooLarge, TooLarge);
        }

        var drops = Path.Combine(Path.GetFullPath(options.Value.StateDirectory), "drops");
        Directory.CreateDirectory(drops, OwnerOnlyDirectory);
        File.SetUnixFileMode(drops, OwnerOnlyDirectory);
        RemoveOld(drops, loggers.CreateLogger(typeof(DroppedFiles)));

        // A random folder of its own: never guessable, never the same twice, so the file can keep its own name.
        var folder = Path.Combine(drops, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
        Directory.CreateDirectory(folder, OwnerOnlyDirectory);
        var path = Path.Combine(folder, CleanName(name));
        try
        {
            await using var kept = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = OwnerOnlyFile,
            });

            // The file is already read whole, so its write is never cut short by the request ending.
            await kept.WriteAsync(file, CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A part-written file is never left behind for the agent (Codex review of #143).
            Directory.Delete(folder, recursive: true);
            return Error(StatusCodes.Status500InternalServerError, $"The file could not be kept: {error.Message}");
        }

        return TypedResults.Json(new { path }, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>
    /// The page's name for the file, made safe to use: only its last part (after any <c>/</c> or <c>\</c>), without
    /// control characters, without leading dots or spaces (so it is never hidden, nor <c>..</c>), and at most
    /// <see cref="MaxNameBytes"/> long with its extension kept. Nothing usable left gives <see cref="NoName"/>.
    /// </summary>
    private static string CleanName(string? name)
    {
        var last = (name ?? "").Replace('\\', '/').Split('/')[^1];
        var clean = new string([.. last.Where(character => !char.IsControl(character) && CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.Format)]).TrimStart('.', ' ').TrimEnd(' ');
        if (clean.Length == 0)
        {
            return NoName;
        }

        if (Encoding.UTF8.GetByteCount(clean) <= MaxNameBytes)
        {
            return clean;
        }

        var extension = Path.GetExtension(clean);
        extension = Encoding.UTF8.GetByteCount(extension) <= MaxNameBytes / 4 ? extension : "";
        var stem = clean[..^extension.Length];
        while (Encoding.UTF8.GetByteCount(stem) + Encoding.UTF8.GetByteCount(extension) > MaxNameBytes)
        {
            stem = stem[..^(char.IsLowSurrogate(stem[^1]) && stem.Length > 1 ? 2 : 1)];
        }

        return stem + extension;
    }

    /// <summary>The whole body, or null when it is over <see cref="MaxBytes"/>.</summary>
    private static async Task<byte[]?> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (kept.Length + read > MaxBytes)
            {
                return null;
            }

            kept.Write(buffer, 0, read);
        }

        return kept.ToArray();
    }

    /// <summary>
    /// Removes what was kept for longer than a day: each drop's folder with its file, and any image kept loose before
    /// files had folders. Anything that cannot be removed now is logged, so a folder that grows is noticed, and tried
    /// again at the next drop.
    /// </summary>
    private static void RemoveOld(string drops, ILogger logger)
    {
        var oldest = DateTime.UtcNow - KeptFor;
        foreach (var entry in Directory.EnumerateFileSystemEntries(drops))
        {
            try
            {
                if (Directory.Exists(entry) && Directory.GetLastWriteTimeUtc(entry) < oldest)
                {
                    Directory.Delete(entry, recursive: true);
                }
                else if (File.Exists(entry) && File.GetLastWriteTimeUtc(entry) < oldest)
                {
                    File.Delete(entry);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A dropped file older than a day could not be removed, {Path}: {Reason}", entry, error.Message);
            }
        }
    }

    private static IResult Error(int status, string message) =>
        TypedResults.Json(new { error = message }, SessionContract.JsonOptions, statusCode: status);
}
