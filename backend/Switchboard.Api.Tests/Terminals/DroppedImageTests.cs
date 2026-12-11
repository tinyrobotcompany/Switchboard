using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// An image dropped on an agent's terminal (Simon, 2026-12-11; ADR-0004, decision of 2026-12-11): the page cannot learn
/// where a dropped file lives, so it sends the image; <c>POST /api/drops</c> keeps it in an owner-only folder and answers
/// with its path, which the page pastes into the terminal as a native terminal does.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class DroppedImageTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];
    private static readonly byte[] Gif = [.. "GIF89a"u8, 1, 2, 3, 4];
    private static readonly byte[] WebP = [.. "RIFF"u8, 0x10, 0, 0, 0, .. "WEBP"u8, 1, 2, 3, 4];

    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public DroppedImageTests() => app = new TerminalsApp(factory, new FakeTerminalHost());

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    private string Drops => Path.Combine(factory.StateDirectory, "drops");

    public static TheoryData<byte[], string> Images => new()
    {
        { Png, ".png" },
        { Jpeg, ".jpg" },
        { Gif, ".gif" },
        { WebP, ".webp" },
    };

    [Theory]
    [MemberData(nameof(Images))]
    public async Task A_dropped_image_is_kept_in_the_drops_folder_and_its_path_is_returned(byte[] image, string extension)
    {
        using var response = await DropAsync(image);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var path = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("path").GetString()!;
        Assert.Equal(Drops, Path.GetDirectoryName(path));
        Assert.Equal(extension, Path.GetExtension(path));
        Assert.Equal(image, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Only_Simon_can_read_the_dropped_images()
    {
        using var response = await DropAsync(Png);
        var path = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("path").GetString()!;

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Drops));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task Two_drops_of_the_same_image_never_share_a_file()
    {
        using var first = await DropAsync(Png);
        using var second = await DropAsync(Png);

        Assert.NotEqual(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(2, Directory.GetFiles(Drops).Length);
    }

    [Theory]
    [InlineData("#!/bin/sh\nrm -rf ~\n")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("")]
    public async Task Anything_but_a_PNG_JPEG_GIF_or_WebP_image_is_refused_and_nothing_is_kept(string body)
    {
        using var response = await DropAsync(Encoding.UTF8.GetBytes(body));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(
            "Only PNG, JPEG, GIF and WebP images can be dropped on an agent.",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        Assert.False(Directory.Exists(Drops) && Directory.EnumerateFiles(Drops).Any());
    }

    [Fact]
    public async Task An_image_over_20_MB_is_refused_and_nothing_is_kept()
    {
        var image = new byte[(20 * 1024 * 1024) + 1];
        Png.CopyTo(image, 0);

        using var response = await DropAsync(image);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.False(Directory.Exists(Drops) && Directory.EnumerateFiles(Drops).Any());
    }

    [Fact]
    public async Task Images_dropped_more_than_a_day_ago_are_removed_at_the_next_drop()
    {
        using var old = await DropAsync(Png);
        var oldPath = JsonDocument.Parse(await old.Content.ReadAsStringAsync()).RootElement.GetProperty("path").GetString()!;
        File.SetLastWriteTimeUtc(oldPath, DateTime.UtcNow.AddHours(-25));
        using var recent = await DropAsync(Gif);
        var recentPath = JsonDocument.Parse(await recent.Content.ReadAsStringAsync()).RootElement.GetProperty("path").GetString()!;

        using var next = await DropAsync(Jpeg);

        Assert.False(File.Exists(oldPath));
        Assert.True(File.Exists(recentPath));
    }

    // Codex review of #143: a day-old entry that cannot be removed must leave a trace, or the folder grows unnoticed.
    [Fact]
    public async Task An_old_entry_that_cannot_be_removed_is_logged_and_the_drop_still_succeeds()
    {
        using (await DropAsync(Png))
        {
        }

        var stuck = Directory.CreateDirectory(Path.Combine(Drops, "stuck"));
        File.WriteAllText(Path.Combine(stuck.FullName, "inside"), "x");
        Directory.SetLastWriteTimeUtc(stuck.FullName, DateTime.UtcNow.AddHours(-25));

        using var response = await DropAsync(Png);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Directory.Exists(stuck.FullName));
        Assert.Contains(factory.Logs.Entries, entry => entry.StartsWith("Warning", StringComparison.Ordinal)
            && entry.Contains("could not be removed", StringComparison.Ordinal) && entry.Contains(stuck.FullName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dropping_needs_the_session_cookie_and_Switchboards_origin()
    {
        using var withoutCookie = await DropAsync(Png, signIn: false);
        using var foreign = await DropAsync(Png, origin: "http://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.False(Directory.Exists(Drops));
    }

    private async Task<HttpResponseMessage> DropAsync(byte[] image, bool signIn = true, string? origin = null)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/drops") { Content = new ByteArrayContent(image) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }
}
