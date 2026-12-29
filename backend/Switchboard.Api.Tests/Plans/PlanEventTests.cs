using System.Diagnostics;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Events;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// #168, PIX-08: <c>/api/events</c> carries each plan once after the snapshot, then a <c>plan</c> event within 1 second
/// of its file changing, and <c>planRemoved</c> when its folder goes. Plan events carry no id, so a reconnect still
/// resumes the sessions from <c>Last-Event-ID</c> (and gets every plan again).
/// </summary>
public sealed class PlanEventTests : IDisposable
{
    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(1);

    private readonly PlanStateFolder state = new();
    private readonly SwitchboardFactory factory;

    public PlanEventTests() => factory = new SwitchboardFactory(state.Root);

    public void Dispose()
    {
        factory.Dispose();
        state.Dispose();
    }

    [Fact]
    public async Task The_plans_follow_the_snapshot_and_a_change_arrives() // TT3
    {
        var id = state.AddFixture("good/plant-care-s3");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);

        Assert.Equal("snapshot", (await stream.NextAsync()).Type);
        var first = await stream.NextAsync();
        Assert.Equal(("plan", ""), (first.Type, first.Id));
        Assert.Equal(7, (int)JsonNode.Parse(first.Data)!["plan"]!["revision"]!);
        Assert.Equal("standard", (string)JsonNode.Parse(first.Data)!["workflow"]!["name"]!);
        Assert.Null((string?)JsonNode.Parse(first.Data)!["plannerTerminal"]);

        state.WriteStart(id, "agent-written-terminal");
        Directory.CreateDirectory(Path.Combine(state.Root, "planners"));
        File.WriteAllText(Path.Combine(state.Root, "planners", id + ".json"), new JsonObject { ["schemaVersion"] = 1, ["terminal"] = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01", ["source"] = "start", ["connectedAt"] = DateTimeOffset.UtcNow.ToString("O") }.ToJsonString());
        await using (var again = await EventStreamClient.ConnectAsync(client, secret))
        {
            await again.NextAsync();
            var recorded = await again.NextAsync(); // PRR2: the live updates carry the recorded planner, as GET /api/plans does.
            Assert.Equal("6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01", (string?)JsonNode.Parse(recorded.Data)!["plannerTerminal"]);
        }

        var plan = state.ReadPlan(id);
        plan["revision"] = 8;
        state.WritePlan(id, plan);
        var change = await stream.NextAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("plan", change.Type);
        Assert.Equal(8, (int)JsonNode.Parse(change.Data)!["plan"]!["revision"]!);
        Assert.Equal("6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01", (string?)JsonNode.Parse(change.Data)!["plannerTerminal"]); // PRR2: actual live update.
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task A_plan_change_arrives_within_a_second()
    {
        var id = state.AddFixture("good/plant-care-s3");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        await stream.NextAsync(); // The snapshot.
        await stream.NextAsync(); // The plan as it is.
        var plan = state.ReadPlan(id);
        plan["revision"] = 8;

        var clock = Stopwatch.StartNew();
        state.WritePlan(id, plan);
        var change = await stream.NextAsync(TimeSpan.FromSeconds(30));
        clock.Stop();

        Assert.Equal(8, (int)JsonNode.Parse(change.Data)!["plan"]!["revision"]!);
        Assert.True(clock.Elapsed < Freshness, $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_plan_that_becomes_unreadable_is_sent_marked_unreadable()
    {
        var id = state.AddFixture("good/plant-care-s3");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        await stream.NextAsync();
        await stream.NextAsync();

        state.WritePlan(id, "{ broken");
        var change = JsonNode.Parse((await stream.NextAsync()).Data)!;

        Assert.True((bool)change["unreadable"]!);
        Assert.Equal(7, (int)change["plan"]!["revision"]!);
    }

    [Fact]
    public async Task A_removed_plan_is_announced()
    {
        var id = state.AddFixture("good/plant-care-s3");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        await stream.NextAsync();
        await stream.NextAsync();

        Directory.Delete(Path.Combine(state.Plans, id), recursive: true);
        var removed = await stream.NextAsync();

        Assert.Equal("planRemoved", removed.Type);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"id":"{{id}}"}"""), JsonNode.Parse(removed.Data)));
    }

    [Fact]
    public async Task A_reconnect_resumes_the_sessions_and_gets_every_plan_again()
    {
        state.AddFixture("good/switchboard-build");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        string lastId;
        await using (var stream = await EventStreamClient.ConnectAsync(client, secret))
        {
            lastId = (await stream.NextAsync()).Id;
        }

        await using var again = await EventStreamClient.ConnectAsync(client, secret, lastId);
        var plan = await again.NextAsync();

        Assert.Equal("plan", plan.Type);
        Assert.Equal("switchboard-plan", (string)JsonNode.Parse(plan.Data)!["plan"]!["id"]!);
        Assert.True(await again.StaysQuietAsync(TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task A_plan_removed_while_the_page_was_away_is_announced_when_it_reconnects()
    {
        var gone = state.AddFixture("good/plant-care-s3");
        state.AddFixture("good/switchboard-build");
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        string lastId;
        await using (var stream = await EventStreamClient.ConnectAsync(client, secret))
        {
            lastId = (await stream.NextAsync()).Id;
        }

        Directory.Delete(Path.Combine(state.Plans, gone), recursive: true);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (await ListsAsync(gone))
        {
            await Task.Delay(50, limit.Token);
        }

        async Task<bool> ListsAsync(string id)
        {
            using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret), limit.Token);
            return (await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync(limit.Token)).Contains(id, StringComparison.Ordinal);
        }

        await using var again = await EventStreamClient.ConnectAsync(client, secret, lastId);
        var events = new List<(string Type, string Data)>();
        for (var i = 0; i < 2; i++)
        {
            var next = await again.NextAsync();
            events.Add((next.Type, next.Data));
        }

        Assert.Contains(events, e => e.Type == "planRemoved" && e.Data.Contains(gone, StringComparison.Ordinal));
    }
}
