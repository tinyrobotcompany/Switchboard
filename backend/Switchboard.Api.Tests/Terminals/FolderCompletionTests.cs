using System.Net;
using System.Text;
using System.Text.Json;
using Switchboard.Api.Terminals;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// Tab completes the project folder in New agent, as a shell does (Simon, 2026-12-10). Only folders inside the home
/// folder are offered, the same limit as starting an agent (SWB-062).
/// </summary>
public sealed class FolderCompletionTests : IDisposable
{
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;
    private readonly string projects;

    public FolderCompletionTests()
    {
        app = new TerminalsApp(factory, terminals);
        projects = Path.Combine(factory.HomeDirectory, "Projects");
        foreach (var name in new[] { "Weather_Station", "Voxa", "voice-notes", ".hidden", "Tempo" })
        {
            Directory.CreateDirectory(Path.Combine(projects, name));
        }

        File.WriteAllText(Path.Combine(projects, "Vault.txt"), "a file, never offered");
    }

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    private string[] Complete(string typed) => ProjectFolder.Completions(factory.HomeDirectory, typed);

    [Fact]
    public void The_folders_starting_with_the_last_part_typed_are_offered_whole()
    {
        Assert.Equal([Path.Combine(projects, "Weather_Station")], Complete(Path.Combine(projects, "Wea")));
    }

    [Fact]
    public void Every_match_is_offered_in_order_with_any_letter_case_and_never_a_file()
    {
        Assert.Equal([Path.Combine(projects, "voice-notes"), Path.Combine(projects, "Voxa")], Complete(Path.Combine(projects, "vo")));
        Assert.DoesNotContain(Complete(Path.Combine(projects, "Va")), path => path.EndsWith("Vault.txt", StringComparison.Ordinal));
    }

    [Fact]
    public void After_a_slash_every_folder_inside_is_offered_but_hidden_ones_only_when_asked_for()
    {
        var all = Complete(projects + "/");

        Assert.Equal(["Tempo", "voice-notes", "Voxa", "Weather_Station"], all.Select(Path.GetFileName));
        Assert.Equal([Path.Combine(projects, ".hidden")], Complete(Path.Combine(projects, ".h")));
    }

    // Simon, 2026-12-11: "/Users/simon" + Tab must complete to "/Users/simonholmes/". Above the home folder, Tab
    // completes each step towards it, and only that: no other user's folder, no other folder beside it.
    [Fact]
    public void Above_the_home_folder_Tab_completes_the_way_to_it_and_nothing_beside_it()
    {
        var home = Path.TrimEndingDirectorySeparator(factory.HomeDirectory);
        var above = Path.GetDirectoryName(home)!;
        Directory.CreateDirectory(Path.Combine(above, "homework"));
        Directory.CreateDirectory(Path.Combine(above, "hoard"));

        Assert.Equal([home], Complete(home[..^2]));
        Assert.Equal([home], Complete(home));
        Assert.Equal([home], Complete(above + "/"));
    }

    [Fact]
    public void From_the_root_Tab_completes_the_first_step_towards_the_home_folder()
    {
        var first = Path.TrimEndingDirectorySeparator(factory.HomeDirectory).Split('/', StringSplitOptions.RemoveEmptyEntries)[0];

        Assert.Equal(["/" + first], Complete("/" + first[..1]));
    }

    [Theory]
    [InlineData("/zz")]
    [InlineData("Projects/We")]
    [InlineData("")]
    public void Nothing_off_the_way_to_the_home_folder_or_not_an_absolute_path_is_offered(string typed)
    {
        Assert.Empty(Complete(typed));
    }

    [Fact]
    public void A_folder_that_does_not_exist_offers_nothing()
    {
        Assert.Empty(Complete(Path.Combine(projects, "Missing", "x")));
    }

    [Fact]
    public async Task The_page_asks_for_completions_once_signed_in()
    {
        using var client = app.CreateLocalClient();
        var typed = Uri.EscapeDataString(Path.Combine(projects, "Wea"));
        // As the page sends it: a same-origin GET carries no Origin header, and needs none (Codex review of #136).
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/folders?path={typed}");
        SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal([Path.Combine(projects, "Weather_Station")], json.RootElement.GetProperty("folders").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task Without_signing_in_no_folder_is_listed()
    {
        using var client = app.CreateLocalClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/folders?path={Uri.EscapeDataString(projects + "/")}");
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
