using System.Net;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// Simon, 2026-12-16: old plans are archived or deleted from the Plan tab (rules K1–K4 in rules-173-171.md). Only the
/// plan's own folder in Switchboard's state is moved or removed, never the project folder, and its planner is ended
/// first so nothing keeps writing to it.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanKeepTests : IDisposable
{
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;
    private readonly string id;

    public PlanKeepTests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, terminals);
        id = state.AddFixture("good/plant-care-s3");
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = Planner;
        state.WritePlan(id, plan);
        state.WriteStart(id, Planner); // Switchboard started it, in this terminal.
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, "/p/plant-care", DateTimeOffset.UnixEpoch));
    }

    private string Live => Path.Combine(state.Plans, id);

    private string Archived => Path.Combine(state.Root, "archive", "plans", id);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    [Fact]
    public async Task Archiving_moves_the_plan_out_of_the_list_ends_its_planner_and_lists_it_as_archived()
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/plans/{id}/archive");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(Directory.Exists(Live));
        Assert.True(File.Exists(Path.Combine(Archived, "plan.json")));
        Assert.Equal([Planner], terminals.Stops); // R26: nothing writes to an archived plan.
        await Eventually(async () => (await ListAsync())["plans"]!.AsArray().Count == 0);
        var list = await ListAsync();
        var archived = Assert.Single(list["archived"]!.AsArray())!;
        Assert.Equal((id, (string)JsonNode.Parse(File.ReadAllText(Path.Combine(Archived, "plan.json")))!["idea"]!), ((string)archived["id"]!, (string)archived["idea"]!));
    }

    [Fact]
    public async Task Restoring_brings_an_archived_plan_back_and_never_replaces_one_with_its_id()
    {
        using (await SendAsync(HttpMethod.Post, $"/api/plans/{id}/archive")) { }

        state.AddFixture("good/plant-care-s3"); // A new plan took the id meanwhile.
        using (var refused = await SendAsync(HttpMethod.Post, $"/api/plans/archived/{id}/restore"))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("A plan with this name is in the list. Archive or delete it first.", await ErrorOf(refused));
            Assert.True(Directory.Exists(Archived));
        }

        Directory.Delete(Live, recursive: true);
        using var restored = await SendAsync(HttpMethod.Post, $"/api/plans/archived/{id}/restore");

        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        Assert.True(File.Exists(Path.Combine(Live, "plan.json")));
        Assert.False(Directory.Exists(Archived));
    }

    [Theory]
    [InlineData("listed")]
    [InlineData("archived")]
    public async Task Deleting_removes_only_the_plan_folder_and_ends_its_planner(string where)
    {
        var project = Path.Combine(state.Root, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "keep.txt"), "kept");
        Directory.CreateSymbolicLink(Path.Combine(Live, "project-link"), project); // Not a plan file; never followed.
        var path = $"/api/plans/{id}";
        if (where == "archived")
        {
            using (await SendAsync(HttpMethod.Post, $"/api/plans/{id}/archive")) { }
            terminals.Stops.Clear();
            path = $"/api/plans/archived/{id}";
        }

        using var response = await SendAsync(HttpMethod.Delete, path);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(Directory.Exists(Live));
        Assert.False(Directory.Exists(Archived));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(project, "keep.txt")));
        Assert.Equal([Planner], terminals.Stops); // Ended if it still runs, whichever list the plan was in.
    }

    [Fact]
    public async Task A_plan_just_started_can_be_deleted_too()
    {
        var starting = Path.Combine(state.Plans, "game-two");
        Directory.CreateDirectory(starting);
        File.WriteAllText(Path.Combine(starting, "start.json"), $$"""{"idea":"x","repository":{"path":"/p","name":null,"isNew":true},"agent":"claudeCode","terminal":"{{Planner}}"}""");
        state.WriteRecord("game-two", Planner, DateTimeOffset.UtcNow, source: "start"); // As Switchboard records it at start (CP4).

        using var response = await SendAsync(HttpMethod.Delete, "/api/plans/game-two");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(Directory.Exists(starting));
        Assert.Equal([Planner], terminals.Stops);
    }

    [Theory]
    [InlineData("POST", "/api/plans/no-such-plan/archive")]
    [InlineData("DELETE", "/api/plans/no-such-plan")]
    [InlineData("DELETE", "/api/plans/_workflows")]
    [InlineData("DELETE", "/api/plans/archived/no-such-plan")]
    [InlineData("POST", "/api/plans/archived/no-such-plan/restore")]
    [InlineData("DELETE", "/api/plans/linked")]
    public async Task A_plan_that_is_not_there_or_not_Switchboard_s_own_is_not_found_and_nothing_changes(string method, string path)
    {
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "plan.json"), "{}");
        Directory.CreateSymbolicLink(Path.Combine(state.Plans, "linked"), elsewhere);

        using var response = await SendAsync(new HttpMethod(method), path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This plan is no longer there. Reload the page.", await ErrorOf(response));
        Assert.True(File.Exists(Path.Combine(elsewhere, "plan.json")));
        Assert.True(Directory.Exists(Path.Combine(state.Plans, "_workflows")));
        Assert.Empty(terminals.Stops);
    }

    // Rules R6 and R10, added after the local review (rules-173-171.md).

    [Theory]
    [InlineData("POST", "archive")]
    [InlineData("DELETE", "")]
    public async Task Only_the_terminal_Switchboard_started_the_plan_in_is_ended_never_one_the_plan_file_names(string method, string action) // R6
    {
        const string other = "7a2d2c8f-3f5a-4d66-8e9b-4a2a2f1fab02";
        terminals.Listed.Add(new OwnedTerminal(other, AgentKind.ClaudeCode, "/p/other", DateTimeOffset.UnixEpoch));
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = other; // plan.json is written by the agent.
        state.WritePlan(id, plan);

        using var response = await SendAsync(new HttpMethod(method), action == "" ? $"/api/plans/{id}" : $"/api/plans/{id}/{action}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([Planner], terminals.Stops);
    }

    [Fact]
    public async Task A_plan_Switchboard_did_not_start_ends_no_terminal() // R6
    {
        File.Delete(Path.Combine(state.Root, "planners", $"{id}.json")); // No record: its start.json alone counts for nothing (CP17).

        using var response = await SendAsync(HttpMethod.Delete, $"/api/plans/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(terminals.Stops);
    }

    [Fact]
    public async Task An_archive_that_is_refused_leaves_the_planner_running() // R10
    {
        Directory.CreateDirectory(Archived);

        using var response = await SendAsync(HttpMethod.Post, $"/api/plans/{id}/archive");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(terminals.Stops);
        Assert.True(Directory.Exists(Live));
    }

    // Rules R21 and R22, added after the third review (rules-173-171.md).

    [Theory]
    [InlineData("POST", "/archive")]
    [InlineData("DELETE", "")]
    public async Task A_plan_still_starting_is_neither_archived_nor_deleted_until_its_planner_runs(string method, string suffix) // R21
    {
        const string starting = "new-game";
        const string notYet = "8b3e3d9f-4a6b-4e77-9fac-5b3b3a2abc03";
        var folder = Path.Combine(state.Plans, starting);
        Directory.CreateDirectory(folder);
        state.WriteStart(starting, notYet);

        using var refused = await SendAsync(new HttpMethod(method), $"/api/plans/{starting}{suffix}");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("This plan is still starting. Try again in a moment.", await ErrorOf(refused));
        Assert.True(Directory.Exists(folder));

        File.SetLastWriteTimeUtc(Path.Combine(folder, "start.json"), DateTime.UtcNow.AddMinutes(-2)); // A start that never ran.
        using var done = await SendAsync(new HttpMethod(method), $"/api/plans/{starting}{suffix}");
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("archive/plans")]
    public async Task An_archive_folder_that_is_a_link_is_never_used(string linked) // R22
    {
        var outside = Path.Combine(state.Root, "outside");
        Directory.CreateDirectory(outside);
        var link = Path.Combine(state.Root, linked);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Directory.CreateSymbolicLink(link, outside);
        Directory.CreateDirectory(Path.Combine(outside, linked == "archive" ? "plans/old" : "old"));
        File.WriteAllText(Path.Combine(outside, linked == "archive" ? "plans/old/start.json" : "old/start.json"), """{"idea":"outside"}""");

        using var archive = await SendAsync(HttpMethod.Post, $"/api/plans/{id}/archive");
        using var delete = await SendAsync(HttpMethod.Delete, "/api/plans/archived/old");

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.NotFound), (archive.StatusCode, delete.StatusCode));
        Assert.True(Directory.Exists(Live));
        Assert.True(Directory.Exists(Path.Combine(outside, linked == "archive" ? "plans/old" : "old")));
        Assert.Empty((await ListAsync())["archived"]!.AsArray());
    }

    [Fact]
    public async Task An_archive_folder_that_cannot_be_read_never_fails_the_plan_list() // R25
    {
        var archive = Path.Combine(state.Root, "archive", "plans");
        Directory.CreateDirectory(Path.Combine(archive, "old"));
        File.SetUnixFileMode(archive, UnixFileMode.None);
        try
        {
            var list = await ListAsync();

            Assert.Single(list["plans"]!.AsArray());
            Assert.Empty(list["archived"]!.AsArray());
        }
        finally
        {
            File.SetUnixFileMode(archive, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Two_deletes_at_once_act_once()
    {
        var first = SendAsync(HttpMethod.Delete, $"/api/plans/{id}");
        var second = SendAsync(HttpMethod.Delete, $"/api/plans/{id}");

        using var a = await first;
        using var b = await second;

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], new[] { a.StatusCode, b.StatusCode }.Order());
        Assert.Single(terminals.Stops);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private async Task<JsonObject> ListAsync()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())?["error"]?.GetValue<string>();

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var tries = 0; tries < 100 && !await condition(); tries++)
        {
            await Task.Delay(50);
        }

        Assert.True(await condition());
    }
}
