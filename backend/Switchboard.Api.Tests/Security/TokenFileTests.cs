using System.Runtime.Versioning;
using Switchboard.Api.Security;

namespace Switchboard.Api.Tests.Security;

/// <summary>ADR-0004 §2: a new 256-bit token per start in &lt;state dir&gt;/token, directory 0700 and file 0600.</summary>
[UnsupportedOSPlatform("windows")]
public sealed class TokenFileTests : IDisposable
{
    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string root = TemporaryDirectory.Create();

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_start_creates_the_state_directory_and_a_256_bit_base64url_token()
    {
        var stateDirectory = Path.Combine(root, "nested", ".switchboard");
        using var factory = new SwitchboardFactory(stateDirectory);

        var token = factory.ReadToken();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(32, Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=").Length);
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(stateDirectory));
        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(factory.TokenPath));
    }

    [Fact]
    public void A_start_tightens_an_existing_directory_and_token_file_and_overwrites_the_token()
    {
        var stateDirectory = Path.Combine(root, ".switchboard");
        Directory.CreateDirectory(stateDirectory);
        File.SetUnixFileMode(stateDirectory, OwnerOnlyDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        var tokenPath = Path.Combine(stateDirectory, "token");
        File.WriteAllText(tokenPath, "old-token");
        File.SetUnixFileMode(tokenPath, OwnerOnlyFile | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        using var factory = new SwitchboardFactory(stateDirectory);

        var token = factory.ReadToken();

        Assert.NotEqual("old-token", token);
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(stateDirectory));
        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(tokenPath));
    }

    [Fact]
    public void Each_start_writes_a_new_token()
    {
        var stateDirectory = Path.Combine(root, ".switchboard");
        string first;
        using (var firstStart = new SwitchboardFactory(stateDirectory))
        {
            first = firstStart.ReadToken();
        }

        using var secondStart = new SwitchboardFactory(stateDirectory);

        Assert.NotEqual(first, secondStart.ReadToken());
    }

    [Fact]
    public async Task The_session_secret_is_never_written_to_disk()
    {
        using var factory = new SwitchboardFactory(Path.Combine(root, ".switchboard"));
        using var client = factory.CreateLocalClient();

        var secret = await factory.SignInAsync(client);

        var file = Assert.Single(Directory.GetFiles(factory.StateDirectory, "*", SearchOption.AllDirectories));
        Assert.Equal(factory.TokenPath, file);
        Assert.DoesNotContain(secret, File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void The_writer_returns_the_token_path_and_leaves_no_staging_file()
    {
        var stateDirectory = Path.GetFullPath(Path.Combine(root, "direct"));

        var path = TokenFile.Write(stateDirectory, "abc");

        Assert.Equal(Path.Combine(stateDirectory, "token"), path);
        Assert.Equal("abc", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(stateDirectory));
    }
}
