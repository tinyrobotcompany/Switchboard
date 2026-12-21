using System.Net;
using System.Text.Json.Nodes;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Switchboard.Application.Plans;
using Switchboard.Api.Tests.Events;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;

namespace Switchboard.Api.Tests.Plans;

public sealed class PlanRecordReadTests : IDisposable
{
    private const string Terminal = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private readonly PlanStateFolder state = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;
    private readonly string id;

    public PlanRecordReadTests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, new FakeTerminalHost());
        id = state.AddFixture("good/plant-care-s3");
        state.WriteStartOnly(id, "agent-written-terminal");
    }

    public void Dispose() { app.Dispose(); factory.Dispose(); state.Dispose(); }

    [Fact]
    public async Task PIF1_List_supplies_an_example_without_creating_a_folder()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        response.EnsureSuccessStatusCode();
        var example = Path.Combine(factory.HomeDirectory, "Projects") + "/";
        Assert.Equal(example, JsonNode.Parse(await response.Content.ReadAsStringAsync())!["folderExample"]?.GetValue<string>());
        Assert.False(Directory.Exists(example));
    }

    [Fact]
    public void PTC1_A_reconnect_cannot_mix_two_record_versions()
    {
        var records = Directory.CreateDirectory(Path.Combine(state.Root, "planners"));
        File.WriteAllText(Path.Combine(records.FullName, id + ".json"),
            """{"source":"start","connectedAt":"2026-01-01T00:00:00Z"}""");
        var reads = 0;
        byte[] Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            reads++;
            File.WriteAllText(path, """{"source":"connect","connectedAt":"2026-02-02T00:00:00Z"}""");
            return bytes;
        }

        var start = Switchboard.Api.Plans.PlanLocks.StartRecordedAt(state.Root, id, Read);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(1, reads);
    }

    [Theory]
    [InlineData("start", "2026-01-01T00:00:00Z", true)]
    [InlineData("connect", "2026-01-01T00:00:00Z", false)]
    [InlineData("start", "bad", false)]
    [InlineData("start", "2999-01-01T00:00:00Z", false)]
    public async Task PTC1_Order_uses_only_the_private_start_time(string source, string when, bool valid)
    {
        var startFile = Path.Combine(state.Plans, id, "start.json");
        var start = JsonNode.Parse(File.ReadAllText(startFile))!;
        start["startedAt"] = "2026-02-02T00:00:00Z";
        File.WriteAllText(startFile, start.ToJsonString());
        var records = Directory.CreateDirectory(Path.Combine(state.Root, "planners"));
        var record = new JsonObject { ["schemaVersion"] = 1, ["terminal"] = Terminal, ["source"] = source, ["connectedAt"] = when };
        File.WriteAllText(Path.Combine(records.FullName, id + ".json"), record.ToJsonString());
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        response.EnsureSuccessStatusCode();
        var row = Assert.Single(JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray())!;
        if (valid) Assert.Equal(DateTimeOffset.Parse(when, System.Globalization.CultureInfo.InvariantCulture), row["startedAt"]?.GetValue<DateTimeOffset>());
        else Assert.Null(row["startedAt"]);
    }

    [Theory]
    [InlineData("list", true)]
    [InlineData("single", true)]
    [InlineData("events", true)]
    [InlineData("list", false)]
    [InlineData("single", false)]
    [InlineData("events", false)]
    public async Task Private_metadata_uses_catalog_identity_even_for_inconsistent_entries(string route, bool ownRecord) // PRR1, PRR2
    {
        Assert.Null(await ReadTerminal()); // Starts the real reader before injecting inconsistent catalog state.
        var records = Path.Combine(state.Root, "planners");
        Directory.CreateDirectory(records);
        var record = new JsonObject { ["schemaVersion"] = 1, ["terminal"] = "other-terminal", ["source"] = "connect", ["connectedAt"] = "2026-01-01T00:00:00Z" };
        File.WriteAllText(Path.Combine(records, "other-plan.json"), record.ToJsonString());
        if (ownRecord)
        {
            record["terminal"] = Terminal;
            File.WriteAllText(Path.Combine(records, id + ".json"), record.ToJsonString());
        }
        var plan = state.ReadPlan(id);
        plan["id"] = "other-plan";
        app.Server.Services.GetRequiredService<PlanCatalog>().Read(id, JsonSerializer.SerializeToElement(plan), null);
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        JsonNode entry;
        if (route == "events")
        {
            await using var events = await EventStreamClient.ConnectAsync(client, secret);
            await events.NextAsync();
            entry = JsonNode.Parse((await events.NextAsync()).Data)!;
        }
        else
        {
            using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get,
                route == "list" ? "/api/plans" : $"/api/plans/{id}"), secret));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            entry = route == "list" ? Assert.Single(body["plans"]!.AsArray())! : body;
        }
        Assert.Equal(ownRecord ? Terminal : null, (string?)entry["plannerTerminal"]);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("absent")]
    [InlineData("file-link")]
    [InlineData("folder-link")]
    [InlineData("large")]
    [InlineData("malformed")]
    [InlineData("non-string")]
    [InlineData("non-object")]
    [InlineData("missing-terminal")]
    public async Task Private_records_are_the_only_source_of_list_metadata(string kind) // PRR1
    {
        var folder = Path.Combine(state.Root, "planners");
        var path = Path.Combine(folder, id + ".json");
        Directory.CreateDirectory(folder);
        var record = new JsonObject { ["schemaVersion"] = 1, ["terminal"] = Terminal, ["source"] = "connect", ["connectedAt"] = "2026-01-01T00:00:00Z" };
        File.WriteAllText(path, record.ToJsonString());
        Assert.Equal(Terminal, await ReadTerminal());
        switch (kind)
        {
            case "absent": File.Delete(path); break;
            case "file-link":
                var target = Path.Combine(state.Root, "outside.json");
                File.Move(path, target);
                File.CreateSymbolicLink(path, target);
                break;
            case "folder-link":
                var outside = Path.Combine(state.Root, "outside");
                Directory.Move(folder, outside);
                Directory.CreateSymbolicLink(folder, outside);
                break;
            case "large": record["pad"] = new string('a', 33 * 1024); File.WriteAllText(path, record.ToJsonString()); break;
            case "malformed": File.WriteAllText(path, "{ bad"); break;
            case "non-string": record["terminal"] = 7; File.WriteAllText(path, record.ToJsonString()); break;
            case "non-object": File.WriteAllText(path, "[]"); break;
            case "missing-terminal": record.Remove("terminal"); File.WriteAllText(path, record.ToJsonString()); break;
        }
        Assert.Equal(kind == "valid" ? Terminal : null, await ReadTerminal());
    }

    private async Task<string?> ReadTerminal()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray())!.AsObject();
        Assert.True(entry.ContainsKey("plannerTerminal"));
        return (string?)entry["plannerTerminal"];
    }
}
