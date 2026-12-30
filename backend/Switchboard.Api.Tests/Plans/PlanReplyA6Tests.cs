using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// BA15: under workflow standard 4 or later, A6 is given only by choosing the issues to build, never by a plain approve
/// on <c>/api/plans/{id}/replies</c>, and <c>approveBatch</c> never goes there (review on #262).
/// </summary>
public sealed class PlanReplyA6Tests : IDisposable
{
    private const string Plan = "coding-factory";
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string PlannerSession = "0b0b0b0b-1111-4222-8333-444444444444";
    private const string BatchOnly = "A6 is given by choosing the issues to build.";
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;

    public PlanReplyA6Tests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, terminals);
        state.AddFixture("batch/coding-factory", Plan); // Revision 41, waiting for A6 at S11 under standard 4.
        File.Copy(PlanStateFolder.Fixture("workflows/standard-4.json"), Path.Combine(state.Workflows, "standard-4.json"), overwrite: true);
        var plan = state.ReadPlan(Plan);
        plan["planner"]!["terminal"] = Planner;
        state.WritePlan(Plan, plan);
        state.WriteStart(Plan, Planner);
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, "/p/coding-factory", DateTimeOffset.UnixEpoch, SessionId: PlannerSession));
        app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(AttentionKind.Finished, null)));
    }

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    private string Replies => Path.Combine(state.Plans, Plan, "replies");

    private string[] ReplyFiles() => Directory.Exists(Replies) ? [.. Directory.EnumerateFiles(Replies).Select(Path.GetFileName)!] : [];

    [Fact]
    public async Task A_plain_approve_of_A6_under_standard_4_is_refused_and_writes_nothing() // BA15
    {
        using var response = await SendAsync(new JsonObject { ["kind"] = "approve", ["target"] = "A6", ["text"] = null });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(BatchOnly, await ErrorOf(response));
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task A_plain_approve_of_A6_is_refused_even_when_the_workflow_copy_cannot_be_read() // BA15: it never fails open
    {
        File.Delete(Path.Combine(state.Workflows, "standard-4.json")); // The plan still says standard 4.

        using var response = await SendAsync(new JsonObject { ["kind"] = "approve", ["target"] = "A6", ["text"] = null });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(BatchOnly, await ErrorOf(response));
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task ApproveBatch_never_goes_through_the_replies_endpoint() // BA15
    {
        using var response = await SendAsync(new JsonObject { ["kind"] = "approveBatch", ["target"] = "A6", ["text"] = null, ["issues"] = new JsonArray(12) });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(BatchOnly, await ErrorOf(response));
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task Issues_on_any_other_reply_are_refused() // BA15, BA16
    {
        using var response = await SendAsync(new JsonObject { ["kind"] = "requestChanges", ["target"] = "A6", ["text"] = "Later", ["issues"] = new JsonArray(12) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task Under_standard_3_a_plain_approve_of_A6_is_still_written() // BA2: A6 stays as it was
    {
        File.Copy(PlanStateFolder.Fixture("workflows/standard-3.json"), Path.Combine(state.Workflows, "standard-3.json"), overwrite: true);
        var plan = state.ReadPlan(Plan);
        plan["workflow"]!["version"] = 3;
        state.WritePlan(Plan, plan);

        using var response = await SendAsync(new JsonObject { ["kind"] = "approve", ["target"] = "A6", ["text"] = null });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(["A6-r41.json"], ReplyFiles());
    }

    private async Task<HttpResponseMessage> SendAsync(JsonObject reply)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var body = new JsonObject { ["revision"] = 41, ["replies"] = new JsonArray(reply) }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{Plan}/replies") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();
}
