using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// #168: <c>GET /api/plans</c> and <c>GET /api/plans/{id}</c> serve the plans Switchboard has read, in the shape the
/// Plan tab reads (frontend/app/_plan/api.ts: <c>{ plans: [{ plan, workflow, unreadable? }] }</c>).
/// </summary>
public sealed class PlanEndpointTests : IDisposable
{
    private readonly PlanStateFolder state = new();
    private readonly Lazy<SwitchboardFactory> factory;

    public PlanEndpointTests() => factory = new(() => new SwitchboardFactory(state.Root));

    public void Dispose()
    {
        if (factory.IsValueCreated)
        {
            factory.Value.Dispose();
        }

        state.Dispose();
    }

    [Theory]
    [InlineData("good/plant-care-s3")]
    [InlineData("good/plant-care-a2")]
    [InlineData("good/switchboard-build")]
    [InlineData("hostile")]
    public async Task A_fixture_plan_is_listed_with_its_workflow_summary(string fixture)
    {
        var id = state.AddFixture(fixture);

        var entry = Assert.Single(await ListAsync());

        Assert.True(JsonNode.DeepEquals(state.ReadPlan(id), entry["plan"]));
        var workflow = entry["workflow"]!.AsObject();
        Assert.Equal(["name", "version", "steps", "approvals"], workflow.Select(p => p.Key));
        Assert.Equal(("standard", 1), ((string)workflow["name"]!, (int)workflow["version"]!));
        Assert.Equal(12, workflow["steps"]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"id":"S1","name":"Intake"}"""), workflow["steps"]![0]));
        Assert.Equal(7, workflow["approvals"]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"id":"A2","step":"S6","what":"Simon approves the PRD"}"""), workflow["approvals"]![1]));
        Assert.False(entry.ContainsKey("unreadable"));
    }

    [Fact]
    public async Task Several_plans_are_listed_by_id()
    {
        state.AddFixture("good/switchboard-build");
        state.AddFixture("good/plant-care-a2");

        var plans = await ListAsync();

        Assert.Equal(["plant-care", "switchboard-plan"], plans.Select(entry => (string)entry["plan"]!["id"]!));
    }

    [Fact]
    public async Task A_plan_whose_workflow_copy_is_unreadable_has_no_workflow()
    {
        state.AddFixture("good/plant-care-s3");
        File.WriteAllText(Path.Combine(state.Workflows, "standard-1.json"), "{ not json");

        var entry = Assert.Single(await ListAsync());

        Assert.Equal(JsonValueKind.Null, entry["workflow"]?.GetValueKind() ?? JsonValueKind.Null);
        Assert.True(entry.ContainsKey("workflow"));
    }

    [Fact]
    public async Task No_plans_folder_is_an_empty_list()
    {
        Directory.Delete(state.Plans);

        Assert.Empty(await ListAsync());
    }

    [Fact]
    public async Task A_plan_is_served_by_its_id()
    {
        var id = state.AddFixture("good/plant-care-a2");
        using var client = factory.Value.CreateLocalClient();
        var secret = await factory.Value.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, $"/api/plans/{id}"), secret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal(12, (int)entry["plan"]!["revision"]!);
        Assert.Equal("standard", (string)entry["workflow"]!["name"]!);
    }

    [Theory]
    [InlineData("no-such-plan")]
    [InlineData("_workflows")]
    [InlineData("..")]
    [InlineData("%2E%2E")]
    [InlineData("Plant-care")]
    [InlineData("plant-care%2Fplan.json")]
    public async Task An_unknown_or_impossible_id_is_not_found(string id)
    {
        state.AddFixture("good/plant-care-a2");
        using var client = factory.Value.CreateLocalClient();
        var secret = await factory.Value.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, $"/api/plans/{id}"), secret));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_plan_never_read_successfully_is_not_listed()
    {
        state.AddFixture("good/plant-care-a2");
        Directory.CreateDirectory(Path.Combine(state.Plans, "never-good"));
        File.Copy(PlanStateFolder.Fixture("bad/plan-extra-field.json"), state.PlanFile("never-good"));

        var plans = await ListAsync();

        Assert.Equal(["plant-care"], plans.Select(entry => (string)entry["plan"]!["id"]!));
    }

    [Fact]
    public async Task A_plan_whose_file_becomes_unreadable_keeps_its_last_good_state_marked_unreadable()
    {
        var id = state.AddFixture("good/plant-care-a2");
        _ = await ListAsync();
        state.WritePlan(id, PlanFolderPadding.Oversized(state.PlanFile(id)));

        var entry = await EventuallyAsync(async () => (await ListAsync()).SingleOrDefault(e => e["unreadable"] is not null));

        Assert.True((bool)entry["unreadable"]!);
        Assert.Equal(12, (int)entry["plan"]!["revision"]!);
        Assert.Equal("standard", (string)entry["workflow"]!["name"]!);
    }

    [Fact]
    public async Task Hostile_and_refused_files_never_stop_the_server()
    {
        state.AddFixture("hostile");
        foreach (var bad in Directory.EnumerateFiles(PlanStateFolder.Fixture("bad")))
        {
            var id = "bad-" + Path.GetFileNameWithoutExtension(bad);
            Directory.CreateDirectory(Path.Combine(state.Plans, id));
            File.Copy(bad, state.PlanFile(id));
        }

        Directory.CreateDirectory(Path.Combine(state.Plans, "deep"));
        File.WriteAllText(state.PlanFile("deep"), new string('[', 100_000));

        Assert.Equal(["hostile"], (await ListAsync()).Select(entry => (string)entry["plan"]!["id"]!));
        using var client = factory.Value.CreateLocalClient();
        using var health = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task Secrets_in_a_plan_are_hidden_from_the_api()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var key = "sk" + "-proj-" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 5));
        var plan = state.ReadPlan(id);
        plan["idea"] = $"Call it with {key}";
        state.WritePlan(id, plan);

        using var client = factory.Value.CreateLocalClient();
        var secret = await factory.Value.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains("Call it with [hidden]", body, StringComparison.Ordinal);
    }

    private async Task<IReadOnlyList<JsonObject>> ListAsync()
    {
        using var client = factory.Value.CreateLocalClient();
        var secret = await factory.Value.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(["plans", "starting", "archived", "folderExample"], body.Select(p => p.Key));
        Assert.Equal(Path.Combine(factory.Value.HomeDirectory, "Projects") + "/", body["folderExample"]!.GetValue<string>()); // PIF1
        return [.. body["plans"]!.AsArray().Select(entry => entry!.AsObject())];
    }

    private static async Task<T> EventuallyAsync<T>(Func<Task<T?>> read) where T : class
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            if (await read() is { } found)
            {
                return found;
            }

            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(50);
        }
    }
}

internal static class PlanFolderPadding
{
    /// <summary>The plan file's JSON padded past the 1 MiB limit, still valid JSON.</summary>
    public static string Oversized(string planFile) => File.ReadAllText(planFile) + new string(' ', 1024 * 1024);
}
