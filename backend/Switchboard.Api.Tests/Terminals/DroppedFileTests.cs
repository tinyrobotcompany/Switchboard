using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// A file dropped on an agent's terminal (Simon, 2026-12-11; any file with its own name since 2026-12-14, issue #162;
/// ADR-0004): the page cannot learn where a dropped file lives, so it sends the file and its name; <c>POST /api/drops</c>
/// keeps it in an owner-only folder of its own and answers with its path, which the page pastes into the terminal as a
/// native terminal does.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class DroppedFileTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Markdown = Encoding.UTF8.GetBytes("# Plan\n\n- one\n");
    private const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public DroppedFileTests() => app = new TerminalsApp(factory, new FakeTerminalHost());

    public void Dispose()
    {
        app.Dispose();
        foreach (var locked in Directory.Exists(Drops) ? Directory.EnumerateDirectories(Drops, "*", SearchOption.AllDirectories) : [])
        {
            File.SetUnixFileMode(locked, OwnerOnlyFolder); // So the test's own folder can be removed.
        }

        factory.Dispose();
    }

    private string Drops => Path.Combine(factory.StateDirectory, "drops");

    [Theory]
    [InlineData("PRD.md")]
    [InlineData("notes for Simon (draft).txt")]
    [InlineData("data.json")]
    [InlineData("archive.zip")]
    [InlineData("photo.png")]
    public async Task Any_dropped_file_is_kept_whole_under_its_own_name_and_its_path_is_returned(string name)
    {
        using var response = await DropAsync(Markdown, name);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var path = PathIn(await response.Content.ReadAsStringAsync());
        Assert.Equal(name, Path.GetFileName(path));
        Assert.Equal(Drops, Path.GetDirectoryName(Path.GetDirectoryName(path)));
        Assert.Equal(Markdown, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData("#!/bin/sh\nrm -rf ~\n", "run.sh")]
    [InlineData("", "empty.txt")]
    public async Task A_script_or_an_empty_file_is_kept_too_but_never_made_runnable(string body, string name)
    {
        using var response = await DropAsync(Encoding.UTF8.GetBytes(body), name);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var path = PathIn(await response.Content.ReadAsStringAsync());
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task Only_Simon_can_read_the_dropped_files()
    {
        using var response = await DropAsync(Png, "photo.png");
        var path = PathIn(await response.Content.ReadAsStringAsync());

        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(Drops));
        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(Path.GetDirectoryName(path)!));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task Two_drops_of_the_same_file_never_share_a_folder()
    {
        using var first = await DropAsync(Markdown, "PRD.md");
        using var second = await DropAsync(Markdown, "PRD.md");

        Assert.NotEqual(PathIn(await first.Content.ReadAsStringAsync()), PathIn(await second.Content.ReadAsStringAsync()));
        Assert.Equal(2, Directory.GetDirectories(Drops).Length);
    }

    // The name comes from the page, so it is cleaned: it can never leave its folder, hide the file or break the terminal.
    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("folder/inner.md", "inner.md")]
    [InlineData(@"..\..\windows.md", "windows.md")]
    [InlineData(".env", "env")]
    [InlineData("...", "dropped-file")]
    [InlineData("bell\u0007\nnew line.md", "bellnew line.md")]
    [InlineData("report\u202Edm.exe", "reportdm.exe")]
    [InlineData("", "dropped-file")]
    [InlineData(null, "dropped-file")]
    public async Task The_name_is_cleaned_before_it_is_used(string? name, string kept)
    {
        using var response = await DropAsync(Markdown, name);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var path = PathIn(await response.Content.ReadAsStringAsync());
        Assert.Equal(kept, Path.GetFileName(path));
        Assert.Equal(Drops, Path.GetDirectoryName(Path.GetDirectoryName(path)));
    }

    [Fact]
    public async Task A_very_long_name_is_shortened_and_keeps_its_extension()
    {
        using var response = await DropAsync(Markdown, new string('a', 400) + ".md");

        var name = Path.GetFileName(PathIn(await response.Content.ReadAsStringAsync()));
        Assert.True(Encoding.UTF8.GetByteCount(name) <= 200, $"{name.Length} characters kept");
        Assert.EndsWith(".md", name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_over_20_MB_is_refused_and_nothing_is_kept()
    {
        using var response = await DropAsync(new byte[(20 * 1024 * 1024) + 1], "big.bin");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(
            "Files over 20 MB cannot be dropped on an agent.",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        Assert.False(Directory.Exists(Drops) && Directory.EnumerateFileSystemEntries(Drops).Any());
    }

    [Fact]
    public async Task Files_dropped_more_than_a_day_ago_are_removed_with_their_folder_at_the_next_drop()
    {
        using var old = await DropAsync(Markdown, "old.md");
        var oldFolder = Path.GetDirectoryName(PathIn(await old.Content.ReadAsStringAsync()))!;
        Directory.SetLastWriteTimeUtc(oldFolder, DateTime.UtcNow.AddHours(-25));
        using var recent = await DropAsync(Markdown, "recent.md");
        var recentPath = PathIn(await recent.Content.ReadAsStringAsync());

        using var next = await DropAsync(Png, "next.png");

        Assert.False(Directory.Exists(oldFolder));
        Assert.True(File.Exists(recentPath));
    }

    [Fact]
    public async Task An_image_kept_before_files_had_folders_is_still_removed_after_a_day()
    {
        Directory.CreateDirectory(Drops);
        var loose = Path.Combine(Drops, "0123456789abcdef.png");
        File.WriteAllBytes(loose, Png);
        File.SetLastWriteTimeUtc(loose, DateTime.UtcNow.AddHours(-25));

        using var next = await DropAsync(Png, "next.png");

        Assert.False(File.Exists(loose));
    }

    // Codex review of #143: a day-old entry that cannot be removed must leave a trace, or the folder grows unnoticed.
    [Fact]
    public async Task An_old_entry_that_cannot_be_removed_is_logged_and_the_drop_still_succeeds()
    {
        var stuck = Directory.CreateDirectory(Path.Combine(Drops, "stuck"));
        var locked = Directory.CreateDirectory(Path.Combine(stuck.FullName, "locked"));
        File.WriteAllText(Path.Combine(locked.FullName, "inside"), "x");
        File.SetUnixFileMode(locked.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute); // Its file cannot be removed.
        Directory.SetLastWriteTimeUtc(stuck.FullName, DateTime.UtcNow.AddHours(-25));

        using var response = await DropAsync(Png, "photo.png");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Directory.Exists(stuck.FullName));
        Assert.Contains(factory.Logs.Entries, entry => entry.StartsWith("Warning", StringComparison.Ordinal)
            && entry.Contains("could not be removed", StringComparison.Ordinal) && entry.Contains(stuck.FullName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dropping_needs_the_session_cookie_and_Switchboards_origin()
    {
        using var withoutCookie = await DropAsync(Png, "photo.png", signIn: false);
        using var foreign = await DropAsync(Png, "photo.png", origin: "http://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.False(Directory.Exists(Drops));
    }

    private static string PathIn(string json) => JsonDocument.Parse(json).RootElement.GetProperty("path").GetString()!;

    private async Task<HttpResponseMessage> DropAsync(byte[] file, string? name, bool signIn = true, string? origin = null)
    {
        using var client = app.CreateLocalClient();
        var address = name is null ? "/api/drops" : $"/api/drops?name={Uri.EscapeDataString(name)}";
        var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new ByteArrayContent(file) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }
}
