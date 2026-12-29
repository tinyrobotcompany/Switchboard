using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Plans;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// Simon, 2026-12-17: a plan started by hand has no start.json, so Simon tells Switchboard which terminal is its planner
/// with <c>POST /api/plans/{id}/planner</c>. The connection rules were agreed before these tests.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanConnectTests : IDisposable
{
    private const string Notice = "Simon replied in the Plan tab. Read the plan state file.";
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const string NotThere = "This plan is no longer there. Reload the page.";
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string PlannerSession = "0b0b0b0b-1111-4222-8333-444444444444";
    private const string Other = "7a2d2c8f-3f5a-4d66-8e9b-4a2a2f1fab02";
    private const string OtherSession = "0c0c0c0c-1111-4222-8333-555555555555";
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;
    private readonly string id;

    public PlanConnectTests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, terminals);
        id = state.AddFixture("good/plant-care-s3"); // Started by hand: no start.json.
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = Other; // What the agent wrote: never trusted.
        state.WritePlan(id, plan);
        Directory.Delete(Path.Combine(Folder, "replies"), recursive: true);
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, "/p/plant-care", DateTimeOffset.UnixEpoch, SessionId: PlannerSession));
        terminals.Listed.Add(new OwnedTerminal(Other, AgentKind.Codex, "/p/other", DateTimeOffset.UnixEpoch, SessionId: OtherSession));
        Waiting(PlannerSession);
        Waiting(OtherSession);
    }

    private string Folder => Path.Combine(state.Plans, id);

    private string Connections => Path.Combine(state.Root, "planners");

    private string Connection => Path.Combine(Connections, $"{id}.json"); // CP4: outside the plan folder, where the planner never writes.

    public void Dispose()
    {
        if (Directory.Exists(Connections))
        {
            File.SetUnixFileMode(Connections, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (Directory.Exists(Folder) && new DirectoryInfo(Folder).LinkTarget is null)
        {
            File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    [Fact]
    public async Task A_plan_started_by_hand_has_no_known_planner_whatever_its_plan_file_names() // CP1
    {
        Assert.Null(await KnownPlannerAsync());
    }

    [Fact]
    public async Task Connect_records_the_chosen_terminal_privately_and_whole() // CP4
    {
        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(PrivateFile, File.GetUnixFileMode(Connection));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Connections));
        Assert.False(File.Exists(Path.Combine(Folder, "planner.json")));
        var written = JsonNode.Parse(File.ReadAllText(Connection))!.AsObject();
        Assert.Equal(["schemaVersion", "terminal", "connectedAt", "source"], written.Select(p => p.Key));
        Assert.Equal("connect", (string)written["source"]!);
        Assert.Equal((1, Planner), ((int)written["schemaVersion"]!, (string)written["terminal"]!));
        Assert.Equal([$"{id}.json"], Directory.EnumerateFileSystemEntries(Connections).Select(Path.GetFileName));
        var at = DateTimeOffset.Parse((string)written["connectedAt"]!, System.Globalization.CultureInfo.InvariantCulture); // CP12: UTC.
        Assert.Equal(TimeSpan.Zero, at.Offset);
        Assert.EndsWith("Z", (string)written["connectedAt"]!, StringComparison.Ordinal);
        Assert.Equal(Planner, await KnownPlannerAsync()); // CP1: known from now on.
    }

    [Fact]
    public async Task The_connected_terminal_is_told_after_a_send_never_the_one_the_plan_file_names() // CP5
    {
        using (await ConnectAsync(Planner)) { }

        using var response = await SendAsync(Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("delete")]
    public async Task Archive_and_delete_end_the_connected_planner(string action) // CP5
    {
        using (await ConnectAsync(Planner)) { }

        using var response = action == "archive"
            ? await RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive")
            : await RequestAsync(HttpMethod.Delete, $"/api/plans/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([Planner], terminals.Stops);
    }

    [Fact]
    public async Task A_planner_file_the_agent_writes_in_its_plan_folder_is_never_trusted() // CP4
    {
        File.WriteAllText(Path.Combine(Folder, "planner.json"), $$"""{"schemaVersion":1,"terminal":"{{Other}}","source":"connect","connectedAt":"2026-12-17T08:00:00Z"}""");

        Assert.Null(await KnownPlannerAsync());
        using (var sent = await SendAsync(Answer("Q-07", "x")))
        {
            Assert.Equal("plannerUnknown", await NoticeOf(sent));
        }

        using var deleted = await RequestAsync(HttpMethod.Delete, $"/api/plans/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await Task.Delay(300);
        Assert.Empty(terminals.Lines);
        Assert.Empty(terminals.Stops);
    }

    [Fact]
    public async Task Archive_moves_the_record_with_the_plan_restore_brings_it_back_and_delete_removes_it() // CP4
    {
        using (await ConnectAsync(Planner)) { }
        using (var archived = await RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        }

        var archivedRecord = Path.Combine(state.Root, "archive", "planners", $"{id}.json");
        Assert.False(File.Exists(Connection));
        Assert.Contains(Planner, File.ReadAllText(archivedRecord));
        // Exercise the real reload path even if archive and restore would otherwise fit in one watcher poll.
        var catalog = app.Server.Services.GetRequiredService<PlanCatalog>();
        await Eventually(() => catalog.Find(id) is null);
        using (var restored = await RequestAsync(HttpMethod.Post, $"/api/plans/archived/{id}/restore"))
        {
            Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        }

        Assert.False(File.Exists(archivedRecord));
        await Eventually(() => catalog.Find(id) is not null);
        Assert.Equal(Planner, await KnownPlannerAsync());
        using var deleted = await RequestAsync(HttpMethod.Delete, $"/api/plans/{id}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task A_start_json_alone_chooses_no_planner_whatever_its_time() // CP17
    {
        state.WriteStartOnly(id, Other); // Written, or rewritten, by the agent in its own plan folder.
        File.SetLastWriteTimeUtc(Path.Combine(Folder, "start.json"), DateTime.UtcNow + TimeSpan.FromDays(1));

        Assert.Null(await KnownPlannerAsync());
        using (var sent = await SendAsync(Answer("Q-07", "x")))
        {
            Assert.Equal("plannerUnknown", await NoticeOf(sent));
        }

        using (var connected = await ConnectAsync(Planner)) // Never "still starting": its time is the agent's (CP16).
        {
            Assert.Equal(HttpStatusCode.NoContent, connected.StatusCode);
        }

        state.WriteStartOnly(id, Other); // Touched again after the connect: the record still wins.
        Assert.Equal(Planner, await KnownPlannerAsync());
    }

    [Fact]
    public async Task Answers_saved_before_connecting_are_announced_at_once() // CP6
    {
        using (var saved = await SendAsync(Answer("Q-07", "x")))
        {
            Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        }

        Assert.Empty(terminals.Lines);

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await Eventually(() => terminals.Lines.Count == 1);
        await Task.Delay(300);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }

    [Fact]
    public async Task Connecting_with_nothing_saved_types_nothing() // CP6
    {
        using (await ConnectAsync(Planner)) { }

        await Task.Delay(300);
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task A_send_to_a_plan_whose_planner_is_not_known_says_how_to_connect_it_never_that_it_ended() // CP7
    {
        using var response = await SendAsync(Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("plannerUnknown", body.GetProperty("notice").GetString());
        Assert.Equal("Saved. Switchboard does not know this plan's planner: connect it from the plan's card.", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_send_to_a_connected_planner_that_has_ended_still_says_it_ended() // CP7
    {
        using (await ConnectAsync(Planner)) { }
        terminals.Listed.RemoveAll(t => t.Id == Planner);

        using var response = await SendAsync(Answer("Q-07", "x"));

        Assert.Equal("plannerEnded", await NoticeOf(response));
        Assert.Equal(Planner, await KnownPlannerAsync()); // CP1: recorded, even when ended.
    }

    [Fact]
    public async Task Connecting_again_is_refused_while_the_connected_planner_runs() // CP8
    {
        using (await ConnectAsync(Planner)) { }
        var before = File.ReadAllText(Connection);

        using var response = await ConnectAsync(Other);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan's planner is connected and running.", await ErrorOf(response));
        Assert.Equal(before, File.ReadAllText(Connection));
    }

    [Fact]
    public async Task Connecting_is_refused_while_the_planner_Switchboard_started_runs() // CP8
    {
        state.WriteStart(id, Planner);

        using var response = await ConnectAsync(Other);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan's planner is connected and running.", await ErrorOf(response));
        Assert.Contains(Planner, File.ReadAllText(Connection)); // Its start record, unchanged.
    }

    [Fact]
    public async Task Connecting_again_is_allowed_once_the_connected_planner_has_ended_even_a_moment_later() // CP8, CP16
    {
        using (await ConnectAsync(Planner)) { }
        terminals.Listed.RemoveAll(t => t.Id == Planner);

        using var response = await ConnectAsync(Other);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Other, await KnownPlannerAsync());
    }

    public static TheoryData<string, string, HttpStatusCode, string> Refusals() => new()
    {
        { "a terminal Switchboard does not run", """{"terminal":"9d9d9d9d-2f4f-4c55-9d8a-3f1f1e0f9a07"}""", HttpStatusCode.Conflict, "That terminal is no longer running. Choose another." }, // CP9
        { "no terminal", "{}", HttpStatusCode.BadRequest, Unreadable }, // CP9
        { "a terminal that is not a string", """{"terminal":7}""", HttpStatusCode.BadRequest, Unreadable }, // CP9
        { "another field", $$"""{"terminal":"{{Planner}}","agent":"codex"}""", HttpStatusCode.BadRequest, Unreadable }, // CP9
        { "a terminal past 64 characters", $$"""{"terminal":"{{new string('a', 65)}}"}""", HttpStatusCode.BadRequest, Unreadable }, // CP9
        { "not JSON", "{ not json", HttpStatusCode.BadRequest, Unreadable }, // CP9
        { "a body past 1 KiB, valid but for its size", "{\"terminal\":\"" + Planner + "\"" + new string(' ', 1100) + "}", HttpStatusCode.BadRequest, Unreadable }, // CP11
        { "a running terminal with a newline", $$"""{"terminal":"{{Planner}}\n"}""", HttpStatusCode.Conflict, "That terminal is no longer running. Choose another." }, // CP10
        { "a running terminal with a space", $$"""{"terminal":" {{Planner}}"}""", HttpStatusCode.Conflict, "That terminal is no longer running. Choose another." }, // CP10
        { "a path", """{"terminal":"../../plans/x"}""", HttpStatusCode.Conflict, "That terminal is no longer running. Choose another." }, // CP10
        { "a running terminal in other letters", $$"""{"terminal":"{{Planner.ToUpperInvariant()}}"}""", HttpStatusCode.Conflict, "That terminal is no longer running. Choose another." }, // CP10
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refused_connect_writes_nothing_and_names_the_problem(string because, string body, HttpStatusCode status, string error) // CP9, CP10, CP11
    {
        using var response = await PostAsync(id, body);

        Assert.True(status == response.StatusCode, because);
        Assert.Equal(error, await ErrorOf(response));
        Assert.False(File.Exists(Connection), because);
        Assert.False(Directory.Exists(Connections) && Directory.EnumerateFileSystemEntries(Connections).Any(), because);
    }

    [Theory]
    [InlineData("not-a-plan")]
    [InlineData("%2E%2E")]
    [InlineData("archived")]
    [InlineData("linked")]
    public async Task A_plan_that_is_not_one_of_Switchboard_s_own_listed_plans_is_not_found(string which) // CP9
    {
        var plan = which;
        if (which == "archived")
        {
            using (await RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive")) { }
            plan = id;
        }
        else if (which == "linked")
        {
            var elsewhere = Path.Combine(state.Root, "elsewhere");
            Directory.Move(Folder, elsewhere);
            Directory.CreateSymbolicLink(Folder, elsewhere);
            plan = id;
        }

        using var response = await PostAsync(plan, Body(Planner));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        if (which != "%2E%2E") // The client collapses it to /api/planner, which no route matches: 404 with no body, as in PlanEndpointTests.
        {
            Assert.Equal(NotThere, await ErrorOf(response));
        }

        Assert.False(Directory.Exists(Connections) && Directory.EnumerateFileSystemEntries(Connections).Any());
    }

    [Theory]
    [InlineData("a link")]
    [InlineData("too large")]
    [InlineData("not JSON")]
    [InlineData("no terminal")]
    public async Task A_planner_file_Switchboard_cannot_trust_is_no_connection_and_never_fails_the_list(string because) // CP11
    {
        state.WriteRecord(id, Planner, DateTimeOffset.UtcNow);
        Assert.Equal(Planner, await KnownPlannerAsync());
        File.Delete(Connection);
        switch (because)
        {
            case "a link":
                var elsewhere = Path.Combine(state.Root, "elsewhere.json");
                File.WriteAllText(elsewhere, $$"""{"schemaVersion":1,"terminal":"{{Planner}}","source":"connect","connectedAt":"2026-12-17T08:00:00Z"}""");
                File.CreateSymbolicLink(Connection, elsewhere);
                break;
            case "too large":
                File.WriteAllText(Connection, $$"""{"schemaVersion":1,"terminal":"{{Planner}}","source":"connect","connectedAt":"2026-12-17T08:00:00Z","pad":"{{new string('a', 33 * 1024)}}"}""");
                break;
            case "not JSON":
                File.WriteAllText(Connection, "{ not json");
                break;
            default:
                File.WriteAllText(Connection, """{"schemaVersion":1,"source":"connect","connectedAt":"2026-12-17T08:00:00Z"}""");
                break;
        }

        Assert.Null(await KnownPlannerAsync());
        using var response = await SendAsync(Answer("Q-07", "x"));
        Assert.Equal("plannerUnknown", await NoticeOf(response));
        await Task.Delay(300);
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task A_write_that_fails_leaves_no_file_and_the_plan_unchanged() // CP13
    {
        var before = Directory.EnumerateFileSystemEntries(Folder).Order().ToList();
        Directory.CreateDirectory(Connection); // A folder where the file must go: the rename fails after the temporary file is written.

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("Switchboard could not record the planner. Try again.", await ErrorOf(response));
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(Folder).Order().ToList());
        Assert.Equal([$"{id}.json"], Directory.EnumerateFileSystemEntries(Connections).Select(Path.GetFileName)); // No temporary file left.
        Assert.Empty(Directory.EnumerateFileSystemEntries(Connection));
        Assert.Null(await KnownPlannerAsync());
    }

    [Fact]
    public async Task A_connect_waits_for_the_plan_s_lock() // CP14
    {
        var gate = Switchboard.Api.Plans.PlanLocks.For(id);
        await gate.WaitAsync();
        Task<HttpResponseMessage> connect;
        try
        {
            connect = ConnectAsync(Planner);
            await Task.Delay(300);
            Assert.False(connect.IsCompleted);
            Assert.False(File.Exists(Connection));
        }
        finally
        {
            gate.Release(); // The lock is shared by every test in this process.
        }

        using var response = await connect;
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Two_connects_of_one_plan_at_once_record_one_planner() // CP14
    {
        var responses = await Task.WhenAll(ConnectAsync(Planner), ConnectAsync(Other));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var winner = (string)JsonNode.Parse(File.ReadAllText(Connection))!["terminal"]!;
        Assert.Equal(winner, await KnownPlannerAsync());
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task A_connect_after_a_delete_finds_no_plan_and_makes_nothing() // CP14
    {
        // That a connect waits for the plan's lock, shared with delete, is A_connect_waits_for_the_plan_s_lock; this is
        // what it finds once the delete has run: no plan, and nothing made again.
        using (var deleted = await RequestAsync(HttpMethod.Delete, $"/api/plans/{id}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var connected = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.NotFound, connected.StatusCode);
        Assert.False(Directory.Exists(Folder));
        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task Two_plans_connecting_the_same_terminal_at_once_never_both_succeed() // CP14
    {
        var second = state.AddFixture("good/switchboard-build");
        var responses = await Task.WhenAll(PostAsync(id, Body(Planner)), PostAsync(second, Body(Planner)));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var refused = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("That terminal is already the planner of another plan.", await ErrorOf(refused));
        Assert.Single(Directory.EnumerateFiles(Connections));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task A_terminal_already_the_planner_of_another_listed_plan_is_refused() // CP14
    {
        var second = state.AddFixture("good/switchboard-build");
        state.WriteStart(second, Planner);

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("That terminal is already the planner of another plan.", await ErrorOf(response));
        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task The_connections_folder_is_made_private_even_when_it_already_exists() // CP4
    {
        Directory.CreateDirectory(Connections);
        File.SetUnixFileMode(Connections, (UnixFileMode)0b111_111_111);

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Connections));
    }

    [Fact]
    public async Task A_connections_folder_that_is_a_link_is_never_read_written_or_deleted_through() // CP11
    {
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        var planted = Path.Combine(elsewhere, $"{id}.json");
        File.WriteAllText(planted, $$"""{"schemaVersion":1,"terminal":"{{Other}}","source":"connect","connectedAt":"2026-12-17T08:00:00Z"}""");
        Directory.CreateSymbolicLink(Connections, elsewhere);

        Assert.Null(await KnownPlannerAsync());
        using (var connect = await ConnectAsync(Planner))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, connect.StatusCode);
        }

        using var deleted = await RequestAsync(HttpMethod.Delete, $"/api/plans/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(terminals.Stops);
        Assert.Contains(Other, File.ReadAllText(planted));
        Assert.Equal([$"{id}.json"], Directory.EnumerateFileSystemEntries(elsewhere).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_terminal_list_that_cannot_be_read_refuses_with_a_message_and_writes_nothing() // CP13
    {
        terminals.ListFailure = new TerminalHostException("tmux did not answer");

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Switchboard could not read its terminals. Try again.", await ErrorOf(response));
        Assert.False(File.Exists(Connection));
    }

    [Theory]
    [InlineData("planners", "planners")]
    [InlineData("archive/planners", "archive/planners")]
    [InlineData("archive/planners", "archive")] // Cannot enter the archive: whether its records exist cannot be told.
    public async Task Planner_records_that_cannot_be_listed_refuse_the_connect_and_write_nothing(string records, string locked) // CP13, CP14
    {
        var folder = Path.Combine(state.Root, records);
        var closed = Path.Combine(state.Root, locked);
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(closed, locked == records ? UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite);
        try
        {
            // Precondition: the folder really cannot be listed (not true as root or where modes are ignored).
            Assert.ThrowsAny<UnauthorizedAccessException>(() => Directory.EnumerateFiles(folder).ToList());

            using var response = await ConnectAsync(Planner);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("Switchboard could not read its planner records. Try again.", await ErrorOf(response));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task A_terminal_already_the_planner_of_an_archived_plan_is_refused() // CP14
    {
        var second = state.AddFixture("good/switchboard-build");
        using (var archived = await RequestAsync(HttpMethod.Post, $"/api/plans/{second}/archive"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        }

        state.WriteRecord(second, Planner, DateTimeOffset.UtcNow - TimeSpan.FromHours(1), archived: true);

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("That terminal is already the planner of another plan.", await ErrorOf(response));
        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task A_plan_still_starting_is_never_connected() // CP16
    {
        state.WriteStart(id, "1e1e1e1e-2f4f-4c55-9d8a-3f1f1e0f9a09", ago: TimeSpan.FromSeconds(5)); // Its terminal is not listed yet.

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan is still starting. Try again in a moment.", await ErrorOf(response));
        Assert.Contains("1e1e1e1e", File.ReadAllText(Connection));
    }

    [Fact]
    public async Task A_record_dated_in_the_future_never_blocks_connecting() // CP16
    {
        state.WriteRecord(id, "1e1e1e1e-2f4f-4c55-9d8a-3f1f1e0f9a09", DateTimeOffset.UtcNow + TimeSpan.FromDays(1), source: "start");

        using var response = await ConnectAsync(Planner);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Planner, await KnownPlannerAsync());
    }

    [Fact]
    public async Task A_listed_plan_and_an_archived_plan_with_the_same_id_never_share_a_record() // CP4
    {
        state.WriteRecord(id, Other, DateTimeOffset.UtcNow - TimeSpan.FromHours(1), archived: true);
        Directory.CreateDirectory(Path.Combine(state.Root, "archive", "plans", id));
        File.Copy(state.PlanFile(id), Path.Combine(state.Root, "archive", "plans", id, "plan.json"));
        using (var connected = await ConnectAsync(Planner))
        {
            Assert.Equal(HttpStatusCode.NoContent, connected.StatusCode);
        }

        using var deleted = await RequestAsync(HttpMethod.Delete, $"/api/plans/archived/{id}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal([Other], terminals.Stops); // The archived plan's own planner, never the listed one's.
        Assert.Equal(Planner, await KnownPlannerAsync());
    }

    private void Waiting(string session) =>
        app.Sessions.Receive(new SessionEvent(session, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(AttentionKind.Finished, null)));

    /// <summary>The terminal GET /api/plans says Switchboard knows as this plan's planner (CP1, CP5).</summary>

    [Theory]
    [InlineData("POST", "/archive")]
    [InlineData("DELETE", "")]
    public async Task An_agent_written_start_time_never_blocks_keep_actions(string method, string suffix) // CP17
    {
        File.Delete(Path.Combine(Folder, "plan.json"));
        state.WriteStartOnly(id, "not-a-running-terminal");
        File.SetLastWriteTimeUtc(Path.Combine(Folder, "start.json"), DateTime.UtcNow.AddDays(1));
        using var response = await RequestAsync(new HttpMethod(method), $"/api/plans/{id}{suffix}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(terminals.Stops);
    }


    [Fact]
    public async Task A_connect_queued_before_deletion_rechecks_existence_after_the_lock() // CP14
    {
        var gate = Switchboard.Api.Plans.PlanLocks.For(id);
        await gate.WaitAsync();
        Task<HttpResponseMessage> pending;
        try
        {
            pending = ConnectAsync(Planner);
            await Task.Delay(100);
            Assert.False(pending.IsCompleted);
            Directory.Delete(Folder, recursive: true);
        }
        finally { gate.Release(); }
        using var response = await pending;
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(File.Exists(Connection));
    }

    [Fact]
    public async Task Unknown_length_requests_are_read_only_to_the_limit_plus_one() // CP11
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var body = new MemoryStream(Encoding.UTF8.GetBytes("{" + new string(' ', 128 * 1024)));
        var response = await app.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.Request.Scheme = "http";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", SwitchboardFactory.Port);
            context.Request.Method = "POST";
            context.Request.Path = $"/api/plans/{id}/planner";
            context.Request.Headers.Origin = SwitchboardFactory.LocalOrigin;
            context.Request.Headers.Cookie = $"{SwitchboardFactory.CookieName}={secret}";
            context.Request.ContentType = "application/json";
            context.Request.Body = body;
        });
        Assert.Equal(400, response.Response.StatusCode);
        Assert.InRange(body.Position, 1, 1025);
        Assert.False(File.Exists(Connection));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_record_move_happens_under_the_connect_lock_after_its_terminal_steps(bool restore) // CP14, CF2
    {
        var second = state.AddFixture("good/switchboard-build");
        var listed = Path.Combine(state.Plans, second);
        var archived = Path.Combine(state.Root, "archive", "plans", second);
        if (restore) { Directory.CreateDirectory(Path.GetDirectoryName(archived)!); Directory.Move(listed, archived); }
        state.WriteRecord(second, Planner, DateTimeOffset.UtcNow.AddHours(-1), archived: restore);
        var record = Path.Combine(state.Root, restore ? "archive/planners" : "planners", second + ".json");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminals.ListHold = hold;
        var move = RequestAsync(HttpMethod.Post, restore ? $"/api/plans/archived/{second}/restore" : $"/api/plans/{second}/archive");
        var locked = false;
        try
        {
            await terminals.ListWaiting.Task.WaitAsync(TimeSpan.FromSeconds(30)); // Precondition: the move is listing terminals.
            terminals.ListHold = null;
            locked = await Switchboard.Api.Plans.PlanLocks.Connects.WaitAsync(TimeSpan.FromSeconds(30)); // CF2: free while it lists.
            Assert.True(locked, "the connect lock is held while terminals are listed");
            hold.TrySetResult();
            await Task.Delay(150);
            Assert.False(move.IsCompleted); // CP14: the record move waits for a connection check in progress.
            Assert.True(File.Exists(record));
        }
        finally
        {
            hold.TrySetResult();
            terminals.ListHold = null;
            if (locked) Switchboard.Api.Plans.PlanLocks.Connects.Release();
        }

        using var moved = await move;
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);
        Assert.False(File.Exists(record));
    }

    [Theory]
    [InlineData("connect")]
    [InlineData("restore")]
    [InlineData("failedWrite")]
    public async Task Every_open_page_learns_of_a_planner_record_change_at_once(string change) // CF1
    {
        string? restored = null;
        if (change == "restore")
        {
            restored = state.AddFixture("good/switchboard-build");
            var archived = Path.Combine(state.Root, "archive", "plans", restored);
            Directory.CreateDirectory(Path.GetDirectoryName(archived)!);
            Directory.Move(Path.Combine(state.Plans, restored), archived);
            state.WriteRecord(restored, Other, DateTimeOffset.UtcNow.AddHours(-1), archived: true);
        }

        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        await using var stream = await Switchboard.Api.Tests.Events.EventStreamClient.ConnectAsync(client, secret);
        Assert.Equal("snapshot", (await stream.NextAsync()).Type);
        var before = await stream.NextAsync();
        Assert.Equal("plan", before.Type);
        Assert.Null((string?)JsonNode.Parse(before.Data)!["plannerTerminal"]); // Precondition: no known planner yet.

        if (change == "failedWrite")
        {
            Directory.CreateDirectory(Connection); // The rename fails, as in CP13.
            using var failed = await ConnectAsync(Planner);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.True(await stream.StaysQuietAsync(TimeSpan.FromSeconds(1)));
            return;
        }

        using (var done = change == "connect" ? await ConnectAsync(Planner) : await RequestAsync(HttpMethod.Post, $"/api/plans/archived/{restored}/restore"))
        {
            Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        }

        var sent = await stream.NextAsync(TimeSpan.FromSeconds(30)); // For a connect, plan.json is unchanged: only the record changed.
        Assert.Equal("plan", sent.Type);
        Assert.Equal(change == "connect" ? Planner : Other, (string?)JsonNode.Parse(sent.Data)!["plannerTerminal"]);
    }

    public static TheoryData<string, string> SlowStepsAndOtherActions()
    {
        var data = new TheoryData<string, string>();
        foreach (var slow in new[] { "connectListing", "keepListing", "endingPlanner" })
        {
            foreach (var other in new[] { "connect", "archive", "restore", "delete" })
            {
                data.Add(slow, other);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SlowStepsAndOtherActions))]
    public async Task A_slow_terminal_step_on_one_plan_never_delays_another_plan(string slow, string other) // CF2
    {
        var second = state.AddFixture("good/switchboard-build");
        if (other == "restore")
        {
            var archived = Path.Combine(state.Root, "archive", "plans", second);
            Directory.CreateDirectory(Path.GetDirectoryName(archived)!);
            Directory.Move(Path.Combine(state.Plans, second), archived);
        }

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<HttpResponseMessage> first;
        if (slow == "endingPlanner")
        {
            state.WriteRecord(id, Planner, DateTimeOffset.UtcNow - TimeSpan.FromHours(1));
            terminals.StopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            terminals.StopHold = hold;
            first = RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive");
        }
        else
        {
            if (slow == "keepListing")
            {
                state.WriteRecord(id, Planner, DateTimeOffset.UtcNow - TimeSpan.FromHours(1)); // A keep action lists only for a recorded planner.
            }

            terminals.ListHold = hold;
            first = slow == "connectListing" ? ConnectAsync(Planner) : RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive");
        }

        try
        {
            // Precondition: the first plan's slow step has started.
            await (slow == "endingPlanner" ? terminals.StopEntered!.Task : terminals.ListWaiting.Task).WaitAsync(TimeSpan.FromSeconds(30));
            terminals.ListHold = null;

            using var second_ = await (other switch
            {
                "connect" => PostAsync(second, Body(Other)),
                "archive" => RequestAsync(HttpMethod.Post, $"/api/plans/{second}/archive"),
                "restore" => RequestAsync(HttpMethod.Post, $"/api/plans/archived/{second}/restore"),
                _ => RequestAsync(HttpMethod.Delete, $"/api/plans/{second}"),
            }).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(HttpStatusCode.NoContent, second_.StatusCode);
            Assert.False(first.IsCompleted);
        }
        finally
        {
            hold.TrySetResult();
            terminals.ListHold = null;
        }

        using var finished = await first;
        Assert.Equal(HttpStatusCode.NoContent, finished.StatusCode);
    }

    private async Task<string?> KnownPlannerAsync()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray().Single(p => (string)p!["plan"]!["id"]! == id)!;
        Assert.True(entry.AsObject().ContainsKey("plannerTerminal"), "the list always says which planner Switchboard knows, null for none");
        return (string?)entry["plannerTerminal"];
    }

    private static string Body(string terminal) => new JsonObject { ["terminal"] = terminal }.ToJsonString();

    private Task<HttpResponseMessage> ConnectAsync(string terminal) => PostAsync(id, Body(terminal));

    private async Task<HttpResponseMessage> PostAsync(string plan, string body)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{plan}/planner") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static JsonObject Answer(string target, string text) => new() { ["kind"] = "answer", ["target"] = target, ["text"] = text };

    private async Task<HttpResponseMessage> SendAsync(params JsonObject[] replies)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var body = new JsonObject { ["revision"] = 7, ["replies"] = new JsonArray([.. replies]) }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{id}/replies") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;

    private static async Task<string?> NoticeOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("notice").GetString();

    private static async Task Eventually(Func<bool> condition)
    {
        for (var tries = 0; tries < 100 && !condition(); tries++)
        {
            await Task.Delay(50);
        }

        Assert.True(condition());
    }
    [Theory]
    [InlineData("busy")]
    [InlineData("permission")]
    [InlineData("question")]
    public async Task Connecting_announces_saved_answers_only_after_the_planner_waits(string stateBefore) // CP6
    {
        using (var saved = await SendAsync(Answer("Q-07", "x"))) Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}",
            stateBefore == "busy" ? new ToolCallStarted("t1", "Bash", "ls")
                : new AttentionRaised(stateBefore == "permission" ? AttentionKind.PermissionPrompt : AttentionKind.QuestionToSimon, null)));
        using var connected = await ConnectAsync(Planner);
        Assert.Equal(HttpStatusCode.NoContent, connected.StatusCode);
        await Task.Delay(300);
        Assert.Empty(terminals.Lines);
        Waiting(PlannerSession);
        await Eventually(() => terminals.Lines.Count == 1);
        await Task.Delay(300);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }
}
