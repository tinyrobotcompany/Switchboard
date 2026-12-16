using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// #170: <c>POST /api/plans</c> starts a plan. Switchboard writes the idea, repository, agent and terminal to the plan
/// folder's <c>start.json</c>, private to Simon, and starts the planner with a fixed first message that names only the
/// plan folder, so the idea never reaches a command line (Option A, agreed by Simon). Every refusal is a plain sentence,
/// and a refused or failed start leaves nothing behind.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanStartTests : IDisposable
{
    private const string HostileIdea = "Water $(rm -rf ~) `id` \"quoted\" 'single' #{session_name} ; && | > /tmp/x \\ été 🌱";
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public PlanStartTests() => app = new TerminalsApp(factory, terminals);

    private string Plans => Path.Combine(factory.StateDirectory, "plans");

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task A_plan_in_an_existing_folder_starts_its_planner_there_from_a_private_start_file()
    {
        var folder = Folder("Voxa");

        using var response = await StartAsync(Existing(folder));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var start = Assert.Single(terminals.Starts);
        Assert.Equal((AgentKind.ClaudeCode, folder), (start.Agent, start.ProjectDirectory));
        Assert.True(Guid.TryParseExact(start.Id, "D", out _));
        var planFolder = Path.Combine(Plans, "voxa");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(planFolder));
        var file = Path.Combine(planFolder, "start.json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        var written = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, (int)written["schemaVersion"]!);
        Assert.Equal(HostileIdea, (string)written["idea"]!);
        Assert.Equal(folder, (string)written["repository"]!["path"]!);
        Assert.Null(written["repository"]!["name"]);
        Assert.False((bool)written["repository"]!["isNew"]!);
        Assert.Equal("claudeCode", (string)written["agent"]!);
        Assert.Equal(start.Id, (string)written["terminal"]!);

        // The first message is fixed: it names the plan folder and nothing Simon typed.
        Assert.Contains(planFolder, start.FirstMessage, StringComparison.Ordinal);
        Assert.Contains("plan skill", start.FirstMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("Water", start.FirstMessage, StringComparison.Ordinal);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("voxa", body.RootElement.GetProperty("id").GetString());
        Assert.Equal(start.Id, body.RootElement.GetProperty("terminal").GetString());
    }

    [Fact]
    public async Task A_new_repository_gets_its_folder_made_and_its_planner_started_in_it()
    {
        var parent = Folder("Projects");
        var folder = Path.Combine(parent, "plant-care");

        using var response = await StartAsync(New(folder, "example/plant-care"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Directory.Exists(folder));
        var start = Assert.Single(terminals.Starts);
        Assert.Equal(folder, start.ProjectDirectory);
        var written = JsonNode.Parse(File.ReadAllText(Path.Combine(Plans, "plant-care", "start.json")))!;
        Assert.Equal(folder, (string)written["repository"]!["path"]!);
        Assert.Equal("example/plant-care", (string)written["repository"]!["name"]!);
        Assert.True((bool)written["repository"]!["isNew"]!);
    }

    [Fact]
    public async Task A_plan_named_like_one_that_exists_gets_the_next_free_id()
    {
        Directory.CreateDirectory(Path.Combine(Plans, "voxa"));
        Directory.CreateDirectory(Path.Combine(Plans, "voxa-2"));

        using var response = await StartAsync(Existing(Folder("Voxa")));

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("voxa-3", body.RootElement.GetProperty("id").GetString());
    }

    public static TheoryData<string, string, HttpStatusCode, string> Refusals => new()
    {
        { "an empty idea", """{"idea":"  ","repository":{"path":"{home}/Voxa","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Describe your idea first." },
        { "an idea too long", """{"idea":"{long}","repository":{"path":"{home}/Voxa","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Keep the idea under 4,000 characters." },
        { "not JSON", "{ not json", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
        { "an unknown agent", """{"idea":"x","repository":{"path":"{home}/Voxa","name":null,"isNew":false},"agent":"gemini"}""", HttpStatusCode.BadRequest, "Choose Claude Code or Codex for the planner." },
        { "a relative folder", """{"idea":"x","repository":{"path":"Voxa","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose an existing folder inside your home folder." },
        { "a folder outside home", """{"idea":"x","repository":{"path":"/usr","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose an existing folder inside your home folder." },
        { "a missing folder", """{"idea":"x","repository":{"path":"{home}/Missing","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose an existing folder inside your home folder." },
        { "a new name not owner/name", """{"idea":"x","repository":{"path":"{home}/Projects/plant-care","name":"plant care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the new repository as owner/name, for example tinyrobotcompany/plant-care." },
        { "a new name that is a dot folder", """{"idea":"x","repository":{"path":"{home}/Projects/..","name":"example/..","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the new repository as owner/name, for example tinyrobotcompany/plant-care." },
        { "a new repository's folder past the schema's 1,024 characters", """{"idea":"x","repository":{"path":"{home}/Projects/{longname}","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder with a shorter path: at most 1,024 characters." },
        { "an existing folder with a line break", """{"idea":"x","repository":{"path":"{home}/Line\nBreak","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's folder with a line break", """{"idea":"x","repository":{"path":"{home}/Projects/plant\ncare","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's parent with a tab", """{"idea":"x","repository":{"path":"{home}/Tab\tParent/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's folder name past 255 bytes", """{"idea":"x","repository":{"path":"{home}/Projects/{longleaf}","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a shorter folder name: at most 255 bytes." },
        { "a new repository with no parent", """{"idea":"x","repository":{"path":"{home}/Nowhere/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Create the new repository in an existing folder inside your home folder." },
        { "a new repository outside home", """{"idea":"x","repository":{"path":"/tmp/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Create the new repository in an existing folder inside your home folder." },
        { "a new repository's folder that exists", """{"idea":"x","repository":{"path":"{home}/Voxa","name":"example/voxa","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.Conflict, "{home}/Voxa already exists. Choose another name, or start the plan in the existing folder." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_request_it_cannot_start_is_refused_in_plain_words_and_leaves_nothing_behind(
        string name, string body, HttpStatusCode status, string error)
    {
        Folder("Voxa");
        Folder("Projects");
        Folder("Line\nBreak"); // R4: folders that exist, so only the control character can refuse them.
        Folder("Tab\tParent");
        var home = factory.HomeDirectory;

        using var response = await SendAsync(body.Replace("{home}", home, StringComparison.Ordinal).Replace("{long}", new string('x', 4001), StringComparison.Ordinal).Replace("{longname}", new string('n', 1030), StringComparison.Ordinal).Replace("{longleaf}", new string('n', 256), StringComparison.Ordinal));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(error.Replace("{home}", ProjectRealPath(home), StringComparison.Ordinal), await ErrorAsync(response));
        Assert.Empty(terminals.Starts);
        Assert.False(Directory.Exists(Plans) && Directory.EnumerateFileSystemEntries(Plans).Any(), name);
        Assert.False(Directory.Exists(Path.Combine(home, "Projects", "plant-care")), name);
    }

    [Fact]
    public async Task An_existing_folder_past_the_schema_s_1024_characters_is_refused_too()
    {
        // Codex review of #195: the limit is the plan state's, so it holds for an existing folder as for a new one.
        // Linux allows such a folder (CI runs there); macOS's PATH_MAX does not, so there it is no folder at all.
        var deep = factory.HomeDirectory;
        while (deep.Length <= 1030)
        {
            deep = Path.Combine(deep, new string('d', 200));
        }

        var made = OperatingSystem.IsLinux();
        if (made)
        {
            Directory.CreateDirectory(deep);
        }

        using var response = await StartAsync(Existing(deep));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(made ? "Choose a folder with a shorter path: at most 1,024 characters." : "Choose an existing folder inside your home folder.", await ErrorAsync(response));
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_planner_that_cannot_start_leaves_no_plan_and_no_new_folder()
    {
        terminals.Failure = new TerminalHostException("tmux is not installed");
        var folder = Path.Combine(Folder("Projects"), "plant-care");

        using var response = await StartAsync(New(folder, "example/plant-care"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("The planner could not be started: tmux is not installed", await ErrorAsync(response));
        Assert.False(Directory.Exists(folder));
        Assert.False(Directory.Exists(Plans) && Directory.EnumerateFileSystemEntries(Plans).Any());
    }

    [Fact]
    public async Task A_failed_start_removes_only_what_it_wrote_and_keeps_what_another_writer_put_in_the_plan_folder()
    {
        // #170 review: undoing a failed start never deletes a folder's contents wholesale. Here a planner wrote
        // plan.json before the start failed; it stays, and only Switchboard's own start.json is removed.
        terminals.AfterStart = start =>
        {
            File.WriteAllText(Path.Combine(Plans, "voxa", "plan.json"), "{}");
            return new TerminalHostException("tmux list-sessions failed");
        };

        using var response = await StartAsync(Existing(Folder("Voxa")));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(File.Exists(Path.Combine(Plans, "voxa", "plan.json")));
        Assert.False(File.Exists(Path.Combine(Plans, "voxa", "start.json")));
    }

    [Fact]
    public async Task A_second_start_in_a_folder_whose_plan_is_still_starting_is_refused_and_says_where_to_look()
    {
        // Option A (Simon, #170 review): a plan is still starting while it has a start.json and no plan.json yet. A
        // second start there would run two planners in one repository, so it is refused until the first has written
        // its plan.json, or for ten minutes at most, so a planner that never wrote one does not block the folder.
        var folder = Folder("Voxa");
        using (var first = await StartAsync(Existing(folder)))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using var again = await StartAsync(Existing(folder));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal($"A plan for {folder} is still starting. Look in Sessions for its planner before starting another.", await ErrorAsync(again));
        Assert.Single(terminals.Starts);
    }

    [Fact]
    public async Task A_folder_typed_in_another_case_is_the_same_folder_where_the_file_system_ignores_case()
    {
        // Round-4 review (#170): macOS and Windows ignore case in paths, so ~/voxa there is the folder whose plan is still
        // starting and a second planner must be refused. Linux keeps case, so there ~/voxa is another folder.
        var folder = Folder("Voxa");
        using (var first = await StartAsync(Existing(folder)))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        var otherCase = Path.Combine(Path.GetDirectoryName(folder)!, "voxa");
        Directory.CreateDirectory(otherCase);
        using var again = await StartAsync(Existing(otherCase));

        Assert.Equal(OperatingSystem.IsLinux() ? HttpStatusCode.Created : HttpStatusCode.Conflict, again.StatusCode);
    }

    [Theory]
    [InlineData("its planner wrote plan.json")]
    [InlineData("it started over ten minutes ago")]
    public async Task A_folder_whose_plan_is_no_longer_starting_takes_another_plan(string because)
    {
        var folder = Folder("Voxa");
        using (var first = await StartAsync(Existing(folder)))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        var planFolder = Path.Combine(Plans, "voxa");
        if (because.Contains("plan.json", StringComparison.Ordinal))
        {
            File.WriteAllText(Path.Combine(planFolder, "plan.json"), "{}");
        }
        else
        {
            File.SetLastWriteTimeUtc(Path.Combine(planFolder, "start.json"), DateTime.UtcNow.AddMinutes(-11));
        }

        using var again = await StartAsync(Existing(folder));

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Starting_a_plan_needs_the_session_and_Switchboard_s_own_page()
    {
        var body = JsonSerializer.Serialize(Existing(Folder("Voxa")));

        using var withoutCookie = await SendAsync(body, signIn: false);
        using var foreign = await SendAsync(body, origin: "http://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Empty(terminals.Starts);
    }

    private static object Existing(string folder) =>
        new { idea = HostileIdea, repository = new { path = folder, name = (string?)null, isNew = false }, agent = "claudeCode" };

    private static object New(string folder, string name) =>
        new { idea = HostileIdea, repository = new { path = folder, name, isNew = true }, agent = "claudeCode" };

    private string Folder(string name)
    {
        var path = Path.Combine(factory.HomeDirectory, name);
        Directory.CreateDirectory(path);
        return ProjectRealPath(path);
    }

    // The real path, as the endpoint records it: the test home may sit under a linked folder, such as /var on macOS.
    private string ProjectRealPath(string path) => Switchboard.Api.Terminals.ProjectFolder.InsideHome(factory.HomeDirectory, path)!;

    private Task<HttpResponseMessage> StartAsync(object request) => SendAsync(JsonSerializer.Serialize(request));

    private async Task<HttpResponseMessage> SendAsync(string body, bool signIn = true, string? origin = null)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/plans") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
    }
}
