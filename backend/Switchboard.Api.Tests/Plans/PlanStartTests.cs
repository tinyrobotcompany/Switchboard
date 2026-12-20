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


    private void OwnStart(string id, string terminal, DateTimeOffset at, string source = "start")
    {
        var folder = Path.Combine(factory.StateDirectory, "planners");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id + ".json"), new JsonObject { ["schemaVersion"] = 1, ["terminal"] = terminal, ["source"] = source, ["connectedAt"] = at.ToString("O") }.ToJsonString());
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("absent")]
    [InlineData("future")]
    [InlineData("connect")]
    [InlineData("stale")]
    [InlineData("missing-terminal")]
    [InlineData("non-string-terminal")]
    public async Task Starting_identity_and_time_come_only_from_the_private_record(string kind) // PRR3
    {
        using (var started = await StartAsync(Existing(Folder("Voxa")))) Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        var ownTerminal = terminals.Starts[0].Id!;
        var at = DateTimeOffset.UtcNow.AddMinutes(kind == "future" ? 5 : kind == "stale" ? -11 : -2);
        OwnStart("voxa", ownTerminal, at, kind == "connect" ? "connect" : "start");
        var path = Path.Combine(Plans, "voxa", "start.json");
        var start = JsonNode.Parse(File.ReadAllText(path))!;
        start["terminal"] = "agent-controlled-terminal";
        File.WriteAllText(path, start.ToJsonString());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(1));
        if (kind == "absent") File.Delete(Path.Combine(factory.StateDirectory, "planners", "voxa.json"));
        if (kind is "missing-terminal" or "non-string-terminal")
        {
            var recordPath = Path.Combine(factory.StateDirectory, "planners", "voxa.json");
            var record = JsonNode.Parse(File.ReadAllText(recordPath))!.AsObject();
            if (kind == "missing-terminal") record.Remove("terminal");
            else record["terminal"] = 42;
            File.WriteAllText(recordPath, record.ToJsonString());
        }
        var listed = (await ListAsync())["starting"]!.AsArray();
        if (kind != "valid") Assert.Empty(listed);
        else
        {
            var entry = Assert.Single(listed)!;
            Assert.Equal(ownTerminal, (string)entry["terminal"]!);
            Assert.Equal(at, DateTimeOffset.Parse((string)entry["startedAt"]!, System.Globalization.CultureInfo.InvariantCulture));
        }
        using var again = await StartAsync(Existing(Folder("Voxa")));
        Assert.Equal(kind == "valid" ? HttpStatusCode.Conflict : HttpStatusCode.Created, again.StatusCode);
    }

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
        { "a new name not owner/name", """{"idea":"x","repository":{"path":"{home}/Projects/plant-care","name":"plant care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty." },
        { "a new name that is a dot folder", """{"idea":"x","repository":{"path":"{home}/Projects/..","name":"example/..","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty." },
        { "a new repository's folder past the schema's 1,024 characters", """{"idea":"x","repository":{"path":"{home}/Projects/{longname}","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder with a shorter path: at most 1,024 characters." },
        { "an existing folder with a line break", """{"idea":"x","repository":{"path":"{home}/Line\nBreak","name":null,"isNew":false},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's folder with a line break", """{"idea":"x","repository":{"path":"{home}/Projects/plant\ncare","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's parent with a tab", """{"idea":"x","repository":{"path":"{home}/Tab\tParent/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder whose path has no line breaks or other control characters." },
        { "a new repository's folder name past 255 bytes", """{"idea":"x","repository":{"path":"{home}/Projects/{longleaf}","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a shorter folder name: at most 255 bytes." },
        // #197 rules: a GitHub name is optional, but a part never starts with "-", where a command would read an option (B6).
        { "a GitHub owner starting with -", """{"idea":"x","repository":{"path":"{home}/Projects/plant-care","name":"-R/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty." },
        { "a GitHub name starting with -", """{"idea":"x","repository":{"path":"{home}/Projects/plant-care","name":"example/--help","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty." },
        { "a new project folder starting with -", """{"idea":"x","repository":{"path":"{home}/Projects/-rf","name":null,"isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Choose a folder name that does not start with -." },
        { "a new project with no folder name", """{"idea":"x","repository":{"path":"{home}/Projects/..","name":null,"isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Create the new project in an existing folder inside your home folder." },
        { "a new repository with no parent", """{"idea":"x","repository":{"path":"{home}/Nowhere/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Create the new project in an existing folder inside your home folder." },
        { "a new repository outside home", """{"idea":"x","repository":{"path":"/tmp/plant-care","name":"example/plant-care","isNew":true},"agent":"claudeCode"}""", HttpStatusCode.BadRequest, "Create the new project in an existing folder inside your home folder." },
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
    public async Task A_new_project_needs_no_GitHub_repository_and_takes_its_id_from_its_folder()
    {
        // B1 (#197, Simon): a new project is a folder; naming its GitHub repository is optional.
        var folder = Path.Combine(Folder("Projects"), "Game Two");

        using var response = await StartAsync(New(folder, null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("game-two", body.RootElement.GetProperty("id").GetString());
        Assert.True(Directory.Exists(folder));
        var repository = JsonNode.Parse(File.ReadAllText(Path.Combine(Plans, "game-two", "start.json")))!["repository"]!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"path":{{JsonSerializer.Serialize(folder)}},"name":null,"isNew":true}"""), repository));
    }

    [Fact]
    public async Task A_start_the_page_gave_up_on_while_it_waited_its_turn_starts_nothing()
    {
        // B5 (#197, Codex on #195): starts run one at a time; a request cancelled while it waits makes nothing.
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = StartAsync(Existing(Folder("Voxa")));
        await Eventually(() => terminals.Starts.Count == 1);
        using var gaveUp = new CancellationTokenSource();
        var second = SendAsync(JsonSerializer.Serialize(Existing(Folder("Projects"))), cancellation: gaveUp.Token);

        await Task.Delay(200); // The second request is waiting its turn.
        await gaveUp.CancelAsync();
        terminals.Hold.SetResult(); // The first start finishes, so the queue moves on.
        using (var started = await first)
        {
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        }

        try
        {
            (await second).Dispose(); // However the abandoned request ends, it must have made nothing.
        }
        catch (OperationCanceledException)
        {
            // The page gave up, so it gets no answer.
        }

        await Task.Delay(200); // Time for a start that wrongly went on.
        Assert.Single(terminals.Starts);
        Assert.Equal(["voxa"], Directory.EnumerateDirectories(Plans).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_plan_whose_planner_has_not_written_its_state_yet_is_listed_as_starting()
    {
        // B2 (#197, absorbs #193's list): Start shows the plan at once, as starting, until its planner writes plan.json.
        var folder = Folder("Voxa");
        string terminal;
        using (var started = await StartAsync(Existing(folder)))
        {
            terminal = JsonDocument.Parse(await started.Content.ReadAsStringAsync()).RootElement.GetProperty("terminal").GetString()!;
        }

        var starting = Assert.Single((await ListAsync())["starting"]!.AsArray())!;
        Assert.Equal(["id", "idea", "repository", "agent", "terminal", "startedAt"], starting.AsObject().Select(p => p.Key));
        Assert.Equal(("voxa", HostileIdea, terminal, "claudeCode"), ((string)starting["id"]!, (string)starting["idea"]!, (string)starting["terminal"]!, (string)starting["agent"]!));
        Assert.Equal(folder, (string)starting["repository"]!["path"]!);

        File.WriteAllText(Path.Combine(Plans, "voxa", "plan.json"), "{}");
        Assert.Empty((await ListAsync())["starting"]!.AsArray());
    }

    [Theory]
    [InlineData("idea")]
    [InlineData("path")]
    [InlineData("name")]
    public async Task Every_text_of_a_starting_plan_is_masked_as_a_plan_s_text_is(string field)
    {
        // #197 review (PSEC-04): a starting plan reaches the Plan tab as a plan does, so a key in any of its texts is hidden.
        var key = "sk" + "-proj-" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 5));
        var plan = Path.Combine(Plans, "voxa");
        Directory.CreateDirectory(plan);
        var start = new JsonObject
        {
            ["idea"] = field == "idea" ? $"Call it with {key}" : "An idea",
            ["repository"] = new JsonObject
            {
                ["path"] = field == "path" ? $"/Users/simon/{key}" : "/Users/simon/voxa",
                ["name"] = field == "name" ? $"acme/{key}" : null,
                ["isNew"] = true,
            },
            ["agent"] = "claudeCode",
            ["terminal"] = "0c9a2d1e-5b7f-4e3a-9c1d-2f4e6a8b0c1d",
        };
        File.WriteAllText(Path.Combine(plan, "start.json"), start.ToJsonString());
        OwnStart("voxa", (string)start["terminal"]!, DateTimeOffset.UtcNow);

        var body = (await ListAsync()).ToJsonString();

        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains("[hidden]", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_file_that_names_the_folder_blocks_a_second_planner_even_if_it_is_not_complete_enough_to_list()
    {
        // #197 review: the one-planner-per-folder guard reads only the folder; listing a plan as starting needs more.
        var folder = Folder("Voxa");
        var plan = Path.Combine(Plans, "voxa");
        Directory.CreateDirectory(plan);
        File.WriteAllText(Path.Combine(plan, "start.json"), $$"""{"repository":{"path":{{JsonSerializer.Serialize(folder)}}},"terminal":null}""");

        OwnStart("voxa", "starting-terminal", DateTimeOffset.UtcNow);
        using var again = await StartAsync(Existing(folder));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Empty((await ListAsync())["starting"]!.AsArray());
    }

    [Theory]
    [InlineData("its own start record is over ten minutes old")]
    [InlineData("its start.json is not JSON")]
    [InlineData("its start.json is a link")]
    [InlineData("its folder is a link")]
    [InlineData("its start.json is over 32 KiB")]
    public async Task A_start_that_is_failed_or_not_Switchboard_s_own_is_not_listed_and_the_list_still_answers(string because)
    {
        // B2 boundary: only a fresh, readable start.json of Switchboard's own is a plan starting; anything else is
        // skipped, never an error for the whole list.
        using (var started = await StartAsync(Existing(Folder("Voxa"))))
        {
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        }

        var plan = Path.Combine(Plans, "voxa");
        var start = Path.Combine(plan, "start.json");
        switch (because)
        {
            case var stale when stale.Contains("old", StringComparison.Ordinal):
                OwnStart("voxa", terminals.Starts[0].Id!, DateTimeOffset.UtcNow.AddMinutes(-11));
                break;
            case var large when large.Contains("KiB", StringComparison.Ordinal):
                var grown = JsonNode.Parse(File.ReadAllText(start))!;
                grown["idea"] = new string('a', 32 * 1024);
                File.WriteAllText(start, grown.ToJsonString());
                break;
            case var broken when broken.Contains("JSON", StringComparison.Ordinal):
                File.WriteAllText(start, "{ not json");
                break;
            case var file when file.Contains("start.json is a link", StringComparison.Ordinal):
                var elsewhere = Path.Combine(factory.HomeDirectory, "start.json");
                File.Move(start, elsewhere);
                File.CreateSymbolicLink(start, elsewhere);
                break;
            default:
                var moved = Path.Combine(factory.HomeDirectory, "voxa-plan");
                Directory.Move(plan, moved);
                Directory.CreateSymbolicLink(plan, moved);
                break;
        }

        Assert.Empty((await ListAsync())["starting"]!.AsArray());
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
            OwnStart("voxa", terminals.Starts[0].Id!, DateTimeOffset.UtcNow.AddMinutes(-11));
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


    [Fact]
    public async Task Starting_writes_a_private_planner_record_outside_the_plan_folder() // PF1, PF2
    {
        var records = Path.Combine(factory.StateDirectory, "planners");
        Directory.CreateDirectory(records);
        File.SetUnixFileMode(records, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead);
        var before = DateTimeOffset.UtcNow;
        using var response = await StartAsync(Existing(Folder("Voxa")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var file = Path.Combine(records, "voxa.json");
        Assert.True(File.Exists(file));
        var record = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, (int)record["schemaVersion"]!);
        Assert.Equal(Assert.Single(terminals.Starts).Id, (string)record["terminal"]!);
        Assert.Equal("start", (string)record["source"]!);
        Assert.InRange(DateTimeOffset.Parse((string)record["connectedAt"]!, System.Globalization.CultureInfo.InvariantCulture), before.AddMilliseconds(-1), DateTimeOffset.UtcNow);
        Assert.EndsWith("Z", (string)record["connectedAt"]!, StringComparison.Ordinal);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(records));
        Assert.Equal([file], Directory.GetFiles(records));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Starting_refuses_a_blocked_records_folder_before_launching(bool linked) // PF2
    {
        var records = Path.Combine(factory.StateDirectory, "planners");
        var outside = Folder("outside");
        if (linked) Directory.CreateSymbolicLink(records, outside);
        else File.WriteAllText(records, "blocked");
        using var response = await StartAsync(Existing(Folder("Voxa")));
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(terminals.Starts);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Assert.False(Directory.Exists(Path.Combine(Plans, "voxa")));
    }

    [Fact]
    public async Task A_failed_launch_removes_its_new_record() // PF2
    {
        terminals.AfterStart = _ => new InvalidOperationException("failed launch");
        using var response = await StartAsync(Existing(Folder("Voxa")));
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var records = Path.Combine(factory.StateDirectory, "planners");
        Assert.False(Directory.Exists(records) && Directory.EnumerateFileSystemEntries(records).Any());
        Assert.False(Directory.Exists(Path.Combine(Plans, "voxa")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Starting_skips_ids_with_existing_records(bool archived, bool dangling) // PF3
    {
        var directory = archived ? Path.Combine(factory.StateDirectory, "archive", "planners") : Path.Combine(factory.StateDirectory, "planners");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "voxa.json");
        if (dangling) File.CreateSymbolicLink(file, Path.Combine(factory.StateDirectory, "missing"));
        else File.WriteAllText(file, "kept");
        using var response = await StartAsync(Existing(Folder("Voxa")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("voxa-2", (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!);
        if (dangling) Assert.NotNull(new FileInfo(file).LinkTarget);
        else Assert.Equal("kept", File.ReadAllText(file));
    }

    private static object Existing(string folder) =>
        new { idea = HostileIdea, repository = new { path = folder, name = (string?)null, isNew = false }, agent = "claudeCode" };

    private static object New(string folder, string? name) =>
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

    [Fact]
    public async Task A_new_plan_never_takes_the_id_of_an_archived_plan() // R20 (third review)
    {
        Directory.CreateDirectory(Path.Combine(factory.StateDirectory, "archive", "plans", "voxa"));

        using var response = await StartAsync(Existing(Folder("Voxa")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("voxa-2", (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!);
    }

    private async Task<HttpResponseMessage> SendAsync(string body, bool signIn = true, string? origin = null, CancellationToken cancellation = default)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/plans") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request, cancellation);
    }

    private async Task<JsonObject> ListAsync()
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/plans");
        SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var tries = 0; tries < 100 && !condition(); tries++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
    }
}
