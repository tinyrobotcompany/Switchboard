using System.Net;
using System.Text.Json.Nodes;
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
        state.WriteStart(id, "agent-written-terminal");
    }

    public void Dispose() { app.Dispose(); factory.Dispose(); state.Dispose(); }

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
