using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;

namespace Switchboard.Api.Terminals;

/// <summary>
/// An image dropped on an agent's terminal (Simon, 2026-12-11; ADR-0004, decision of 2026-12-11). A native terminal
/// types the dropped file's path; a web page is never told where a dropped file lives, only what it holds. So the page
/// sends the image here, Switchboard keeps it in <c>~/.switchboard/drops</c> (owner-only) and answers with its path,
/// which the page pastes into the terminal. The guard has already checked Host, Origin and the session cookie.
/// </summary>
public static class DroppedImages
{
    /// <summary>The largest image kept. Claude Code itself shrinks images it sends, so photos fit easily.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    /// <summary>How long a dropped image is kept: long enough for the agent to read it, short enough not to pile up.</summary>
    private static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    private const string Refused = "Only PNG, JPEG, GIF and WebP images can be dropped on an agent.";
    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void MapDrops(this WebApplication app)
    {
        app.MapPost("/api/drops", DropAsync);
    }

    private static async Task<IResult> DropAsync(
        HttpContext context, IOptions<LocalServerOptions> options, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Switchboard keeps dropped images with Unix file modes.");
        }

        if (context.Request.ContentLength > MaxBytes)
        {
            return Error(StatusCodes.Status413RequestEntityTooLarge, TooLarge);
        }

        var image = await ReadAsync(context.Request.Body, cancellationToken);
        if (image is null)
        {
            return Error(StatusCodes.Status413RequestEntityTooLarge, TooLarge);
        }

        if (ExtensionOf(image) is not { } extension)
        {
            return Error(StatusCodes.Status415UnsupportedMediaType, Refused);
        }

        var folder = Path.Combine(Path.GetFullPath(options.Value.StateDirectory), "drops");
        Directory.CreateDirectory(folder, OwnerOnlyDirectory);
        File.SetUnixFileMode(folder, OwnerOnlyDirectory);
        RemoveOld(folder, loggers.CreateLogger(typeof(DroppedImages)));

        // A random name: never guessable, never the same twice, and nothing of the original name reaches the terminal.
        var path = Path.Combine(folder, $"{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}{extension}");
        try
        {
            await using var file = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = OwnerOnlyFile,
            });

            // The image is already read whole, so its write is never cut short by the request ending.
            await file.WriteAsync(image, CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A part-written image is never left behind for the agent (Codex review of #143).
            File.Delete(path);
            return Error(StatusCodes.Status500InternalServerError, $"The image could not be kept: {error.Message}");
        }

        return TypedResults.Json(new { path }, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
    }

    private const string TooLarge = "Images over 20 MB cannot be dropped on an agent.";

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

    /// <summary>The image's extension, read from its first bytes rather than from any name or type the page gives.</summary>
    private static string? ExtensionOf(ReadOnlySpan<byte> image) =>
        image.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? ".png"
        : image.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg"
        : image.StartsWith("GIF87a"u8) || image.StartsWith("GIF89a"u8) ? ".gif"
        : image.Length >= 12 && image.StartsWith("RIFF"u8) && image[8..12].SequenceEqual("WEBP"u8) ? ".webp"
        : null;

    /// <summary>
    /// Removes what was kept for longer than a day. Anything that cannot be removed now is logged, so a folder that grows
    /// is noticed, and tried again at the next drop.
    /// </summary>
    private static void RemoveOld(string folder, ILogger logger)
    {
        var oldest = DateTime.UtcNow - KeptFor;
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(entry) < oldest)
                {
                    File.Delete(entry);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A dropped image older than a day could not be removed, {Path}: {Reason}", entry, error.Message);
            }
        }
    }

    private static IResult Error(int status, string message) =>
        TypedResults.Json(new { error = message }, SessionContract.JsonOptions, statusCode: status);
}
