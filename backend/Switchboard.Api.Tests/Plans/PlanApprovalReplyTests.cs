using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Plans;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// Simon approves, requests changes or comments in the Plan tab, never in a terminal (Simon, 2026-12-17):
/// <c>POST /api/plans/{id}/replies</c> takes approval replies (contract "Replies"). Rules APB7 to APB12, APB14, APB15,
/// APB18 and APB19 in docs/rules/APB-plan-approvals-backend.md, agreed with Simon before these tests.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanApprovalReplyTests : IDisposable
{
    private const string Notice = "Simon replied in the Plan tab. Read the plan state file.";
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string PlannerSession = "0b0b0b0b-1111-4222-8333-444444444444";
    private const int Revision = 31;
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;
    private readonly string id;

    public PlanApprovalReplyTests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, terminals);
        id = state.AddFixture("good/plant-care-a1"); // Revision 31, waiting for A1 with its stack review.
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = Planner;
        state.WritePlan(id, plan);
        state.WriteStart(id, Planner);
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, "/p/plant-care", DateTimeOffset.UnixEpoch, SessionId: PlannerSession));
        app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(AttentionKind.Finished, null)));
    }

    private string Replies => Path.Combine(state.Plans, id, "replies");

    private IEnumerable<string> Files => Directory.Exists(Replies) ? Directory.EnumerateFileSystemEntries(Replies).Select(Path.GetFileName).Order(StringComparer.Ordinal)! : [];

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("requestChanges")]
    [InlineData("comment")]
    public async Task An_A5_stack_review_outside_S9_remains_approvable(string kind) // BKL4 APU1
    {
        var file = Path.Combine(state.Workflows, "standard-1.json");
        var workflow = File.ReadAllText(file);
        File.WriteAllText(file, workflow.Replace("\"A1\"", "\"swap\"", StringComparison.Ordinal)
            .Replace("\"A5\"", "\"A1\"", StringComparison.Ordinal)
            .Replace("\"swap\"", "\"A5\"", StringComparison.Ordinal));
        var plan = state.ReadPlan(id);
        plan["waitingFor"]!["approval"] = "A5";
        state.WritePlan(id, plan);
        using var response = await PostCurrentAsync(new JsonObject
        {
            ["revision"] = Revision,
            ["replies"] = new JsonArray(Reply(kind, "A5", "Decision")),
        }.ToJsonString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = Assert.Single(Files);
        if (kind == "comment") Assert.StartsWith("comment-", saved, StringComparison.Ordinal);
        else Assert.Equal("A5-r31.json", saved);
    }

    [Theory]
    [InlineData("approve", true)]
    [InlineData("approve", false)]
    [InlineData("comment", true)]
    [InlineData("comment", false)]
    [InlineData("requestChanges", true)]
    [InlineData("requestChanges", false)]
    public async Task Only_recorded_backlogs_receive_A5_replies(string kind, bool changed) // BKL4 BKL5
    {
        var plan = state.ReadPlan(id);
        for (var index = 4; index < 8; index++)
        {
            plan["steps"]![index]!["status"] = "done";
        }

        plan["steps"]![8]!["status"] = "waitingForSimon";
        plan["waitingFor"] = JsonNode.Parse("""{"kind":"approval","step":"S9","approval":"A5","outputs":["backlog"]}""");
        plan["outputs"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"backlog","kind":"backlog","title":"Backlog","file":"backlog.md","step":"S9","pullRequest":null,"parts":[]}
            """));
        var file = Path.Combine(state.Plans, id, "backlog.md");
        File.WriteAllText(file, "## PLT-001 Plant");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        plan["history"]!.AsArray().Add(new JsonObject
        {
            ["kind"] = "outputRecorded", ["target"] = "S9", ["text"] = $"backlog sha256 {hash}",
            ["by"] = "planner", ["source"] = "planner", ["at"] = plan["updatedAt"]!.DeepClone(),
        });
        plan["waitingFor"]!["approvalRevision"] = Revision;
        state.WritePlan(id, plan);
        using var stale = await PostCurrentAsync(new JsonObject
        {
            ["revision"] = Revision - 1,
            ["replies"] = new JsonArray(Reply(kind, "A5", "Old decision")),
        }.ToJsonString());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Empty(Files);

        if (changed)
        {
            File.AppendAllText(file, "revised");
        }
        state.WritePlan(id, plan);
        using var response = await PostCurrentAsync(new JsonObject
        {
            ["revision"] = Revision,
            ["replies"] = new JsonArray(Reply(kind, "A5", "Decision")),
        }.ToJsonString());
        Assert.Equal(changed ? HttpStatusCode.Conflict : HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(changed, !Files.Any());
    }

    [Theory]
    [InlineData("approve", 29)]
    [InlineData("approve", 31)]
    [InlineData("requestChanges", 29)]
    [InlineData("requestChanges", 31)]
    public async Task Processed_comment_never_occupies_the_decision_filename(string kind, int seen) // AR2, AR3, APB10
    {
        var plan = state.ReadPlan(id);
        plan["revision"] = 29;
        plan["waitingFor"]!["approvalRevision"] = 29;
        state.WritePlan(id, plan);
        using var comment = await PostCurrentAsync("""{"revision":29,"replies":[{"kind":"comment","target":"A1","text":"Why?"}]}""");
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        var name = Assert.Single(Files);
        Assert.StartsWith("comment-", name, StringComparison.Ordinal);

        // The planner records the comment, keeps the wait open, then archives the reply.
        plan["revision"] = Revision;
        state.WritePlan(id, plan);
        var done = Directory.CreateDirectory(Path.Combine(Replies, "done"));
        File.Move(Path.Combine(Replies, name), Path.Combine(done.FullName, name));
        using var decision = await PostCurrentAsync(new JsonObject
        {
            ["revision"] = seen,
            ["replies"] = new JsonArray(Reply(kind, "A1", "Decision")),
        }.ToJsonString());

        Assert.Equal(HttpStatusCode.Created, decision.StatusCode);
        Assert.Equal(["A1-r29.json", "done"], Files);
        Assert.Equal(kind, (string)Written("A1-r29.json")["kind"]!);
        Assert.True(File.Exists(Path.Combine(done.FullName, name)));
    }

    [Theory]
    [InlineData(29, 31)]
    [InlineData(1000000000, 1000000002)]
    public async Task Pending_decision_blocks_another_tab_after_comments(int opening, int current) // AR4
    {
        var plan = state.ReadPlan(id);
        plan["revision"] = current;
        plan["waitingFor"]!["approvalRevision"] = opening;
        state.WritePlan(id, plan);
        Directory.CreateDirectory(Replies);
        var name = $"A1-r{opening}.json";
        var file = Path.Combine(Replies, name);
        const string pending = """{"kind":"approve","target":"A1"}""";
        File.WriteAllText(file, pending);
        using var response = await PostCurrentAsync($$"""{"revision":{{current}},"replies":[{"kind":"requestChanges","target":"A1","text":"Again"}]}""");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A1 is already sent: the planner has not read it yet.", await ErrorOf(response));
        Assert.Equal([name], Files);
        Assert.Equal(pending, File.ReadAllText(file));
        Assert.Empty(terminals.Lines);
    }

    [Theory]
    [InlineData(28, false)]
    [InlineData(29, true)]
    [InlineData(30, true)]
    [InlineData(31, true)]
    [InlineData(32, false)]
    public async Task Decision_uses_one_file_across_comment_revisions(int seen, bool accepted) // AR3
    {
        var plan = state.ReadPlan(id);
        plan["waitingFor"]!["approvalRevision"] = 29;
        state.WritePlan(id, plan);
        using var result = await PostAsync($$"""{"revision":{{seen}},"replies":[{"kind":"approve","target":"A1","text":null}]}""");
        if (!accepted)
        {
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            Assert.Empty(Files);
            Assert.Empty(terminals.Lines);
            return;
        }

        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        Assert.Equal(["A1-r29.json"], Files);
        Assert.Equal(29, (int)Written("A1-r29.json")["revision"]!);
        Directory.CreateDirectory(Path.Combine(Replies, "done"));
        File.Move(Path.Combine(Replies, "A1-r29.json"), Path.Combine(Replies, "done", "A1-r29.json"));
        using var repeat = await SendAsync(Reply("requestChanges", "A1", "Again"));
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal("A1 is already answered", await ErrorOf(repeat));
        Assert.Equal(["done"], Files);
    }

    [Fact]
    public async Task Approve_writes_one_private_reply_for_the_revision_and_tells_the_planner() // APB7, APB10, APB12
    {
        using var response = await SendAsync(Reply("approve", "A1", null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["A1-r31.json"], Files);
        var written = Written("A1-r31.json");
        Assert.Equal(("tab", "approve", "A1"), ((string)written["source"]!, (string)written["kind"]!, (string)written["target"]!));
        Assert.Null(written["text"]);
        Assert.Null(written["part"]);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(Replies, "A1-r31.json")));
        await Eventually(() => terminals.Lines.Contains((Planner, Notice)));
    }

    [Fact]
    public async Task Approve_may_carry_a_note() // APB7
    {
        using var response = await SendAsync(Reply("approve", "A1", "Good stack"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(("approve", "Good stack"), ((string)Written("A1-r31.json")["kind"]!, (string)Written("A1-r31.json")["text"]!));
    }

    [Fact]
    public async Task Request_changes_carries_Simons_comment() // APB7
    {
        using var response = await SendAsync(Reply("requestChanges", "A1", "Keep Cosmos DB"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(("requestChanges", "Keep Cosmos DB"), ((string)Written("A1-r31.json")["kind"]!, (string)Written("A1-r31.json")["text"]!));
    }

    [Fact]
    public async Task A_comment_on_one_row_names_its_part_and_comments_can_be_many() // APB8, APB10
    {
        using var response = await SendAsync(
            Reply("comment", "A1", "Why not Cosmos DB?", new JsonObject { ["output"] = "stack-review", ["id"] = "data-storage" }),
            Reply("comment", "A1", "The rest looks right"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var names = Files.ToList();
        Assert.Equal(2, names.Count);
        Assert.All(names, name => Assert.Matches("^comment-[0-9]+-[0-9a-f]{8}\\.json$", name));
        var parts = names.Select(Written).Select(c => c["part"]?.ToJsonString() ?? "null").Order(StringComparer.Ordinal);
        Assert.Equal(["null", """{"output":"stack-review","id":"data-storage"}"""], parts);
    }

    public static TheoryData<string, string, HttpStatusCode, string> Refusals() => new()
    {
        { "APB7 another approval", """[{"kind":"approve","target":"A2","text":null}]""", HttpStatusCode.Conflict, "the plan is not waiting for A2" },
        { "APB7 request changes without a comment", """[{"kind":"requestChanges","target":"A1","text":"  "}]""", HttpStatusCode.BadRequest, "Say what should change." },
        { "APB7 a comment without text", """[{"kind":"comment","target":"A1","text":null}]""", HttpStatusCode.BadRequest, "Type a comment first." },
        { "APB7 APB16 a comment past 4,000 characters", $$"""[{"kind":"comment","target":"A1","text":"{{new string('a', 4001)}}"}]""", HttpStatusCode.BadRequest, "Keep the comment to 4,000 characters." },
        { "APB7 an approval target that is not an approval", """[{"kind":"approve","target":"Q-07","text":null}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB8 a row that is not there", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"stack-review","id":"mainframe"}}]""", HttpStatusCode.Conflict, "there is no part mainframe in stack-review" },
        { "APB8 an output that is not there", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"prd","id":"G-02"}}]""", HttpStatusCode.Conflict, "there is no output prd" },
        { "APB8 approve with a part", """[{"kind":"approve","target":"A1","text":null,"part":{"output":"stack-review","id":"backend"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB8 an answer with a part", """[{"kind":"answer","target":"Q-07","text":"x","part":{"output":"stack-review","id":"backend"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB15 a part id that is a path", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"stack-review","id":"../plan"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB15 an output id that is a path", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"../plan","id":"backend"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB15 a part with another field", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"stack-review","id":"backend","file":"plan.json"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB9 two decisions", """[{"kind":"approve","target":"A1","text":null},{"kind":"requestChanges","target":"A1","text":"x"}]""", HttpStatusCode.BadRequest, "Send one decision at a time." },
        { "APB9 two decisions for different approvals", """[{"kind":"approve","target":"A1","text":null},{"kind":"requestChanges","target":"A2","text":"x"}]""", HttpStatusCode.BadRequest, "Send one decision at a time." },
        { "APB15 a part without its output", """[{"kind":"comment","target":"A1","text":"x","part":{"foo":"stack-review","id":"backend"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB15 a part without its id", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"stack-review","foo":"backend"}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB15 a part id that is not text", """[{"kind":"comment","target":"A1","text":"x","part":{"output":"stack-review","id":7}}]""", HttpStatusCode.BadRequest, Unreadable },
        { "APB9 a decision with answers", """[{"kind":"approve","target":"A1","text":null},{"kind":"answer","target":"Q-07","text":"x"}]""", HttpStatusCode.BadRequest, "Send the approval on its own, without answers." },
        { "APB7 APB9 a comment for another approval beside one for A1", """[{"kind":"comment","target":"A1","text":"x"},{"kind":"comment","target":"A2","text":"y"}]""", HttpStatusCode.Conflict, "the plan is not waiting for A2" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refused_send_writes_nothing_and_names_the_problem(string because, string replies, HttpStatusCode status, string error) // APB14
    {
        using var response = await PostAsync($$"""{"revision":{{Revision}},"replies":{{replies}}}""");

        Assert.True(status == response.StatusCode, because);
        Assert.Equal(error, await ErrorOf(response));
        Assert.Empty(Files);
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task A_decision_with_comments_is_sent_whole() // APB9
    {
        using var response = await SendAsync(
            Reply("requestChanges", "A1", "Keep Cosmos DB"),
            Reply("comment", "A1", "On this row", new JsonObject { ["output"] = "stack-review", ["id"] = "data-storage" }),
            Reply("comment", "A1", "And in general"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(3, Files.Count());
        Assert.Contains("A1-r31.json", Files);
    }

    [Fact]
    public async Task A_sends_comments_come_before_its_decision_in_the_order_the_planner_reads() // APB9: by at, so none is refused as old
    {
        using var response = await SendAsync(
            Reply("requestChanges", "A1", "Keep Cosmos DB"),
            Reply("comment", "A1", "On this row", new JsonObject { ["output"] = "stack-review", ["id"] = "data-storage" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var comment = DateTimeOffset.Parse((string)Written(Files.Single(name => name.StartsWith("comment-", StringComparison.Ordinal)))["at"]!, System.Globalization.CultureInfo.InvariantCulture);
        var decision = DateTimeOffset.Parse((string)Written("A1-r31.json")["at"]!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(comment < decision, $"comment at {comment:O} must come before the decision at {decision:O}");
    }

    [Fact]
    public async Task A_decision_not_yet_read_is_never_sent_again_but_comments_still_are() // APB10, APB11
    {
        using (var first = await SendAsync(Reply("approve", "A1", null)))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using var again = await SendAsync(Reply("requestChanges", "A1", "On second thoughts"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("A1 is already sent: the planner has not read it yet.", await ErrorOf(again));
        Assert.Equal("approve", (string)Written("A1-r31.json")["kind"]!);

        using var comment = await SendAsync(Reply("comment", "A1", "One more thing"));
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        Assert.Equal(2, Files.Count());
    }

    [Fact]
    public async Task Two_decisions_sent_at_once_act_once() // APB10, APB19
    {
        var sends = await Task.WhenAll(
            SendAsync(Reply("approve", "A1", null)),
            SendAsync(Reply("requestChanges", "A1", "Keep Cosmos DB")));

        Assert.Equal(1, sends.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, sends.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(["A1-r31.json"], Files);
        foreach (var response in sends)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task A_send_checks_and_writes_only_while_it_holds_the_plans_lock() // APB9, APB14, APB19
    {
        // Another send holds the plan: this one, a decision with comments, writes nothing until it ends.
        var gate = PlanLocks.For(id);
        await gate.WaitAsync();
        Task<HttpResponseMessage> waiting;
        try
        {
            var part = new JsonObject { ["output"] = "stack-review", ["id"] = "data-storage" };
            waiting = SendAsync(
                Reply("comment", "A1", "Losing comment one", part),
                Reply("comment", "A1", "Losing comment two", part.DeepClone().AsObject()),
                Reply("requestChanges", "A1", "Keep Cosmos DB"));
            await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(waiting.IsCompleted);
            Assert.Empty(Files);

            // The other send decided A1 meanwhile.
            Directory.CreateDirectory(Replies);
            File.WriteAllText(Path.Combine(Replies, "A1-r31.json"), """{"kind":"approve"}""");
        }
        finally
        {
            gate.Release();
        }

        using var refused = await waiting;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(["A1-r31.json"], Files); // None of its comments was ever written.
    }

    [Fact]
    public async Task A_decision_the_planner_has_read_but_not_yet_recorded_is_not_given_again() // APB10
    {
        using (var first = await SendAsync(Reply("approve", "A1", null)))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        Directory.CreateDirectory(Path.Combine(Replies, "done"));
        File.Move(Path.Combine(Replies, "A1-r31.json"), Path.Combine(Replies, "done", "A1-r31.json")); // Read; plan.json is still at 31.

        using var again = await SendAsync(Reply("requestChanges", "A1", "On second thoughts"));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("A1 is already answered", await ErrorOf(again));
        Assert.Equal(["done"], Files);
    }

    private JsonObject Written(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Replies, name)))!.AsObject();

    private static JsonObject Reply(string kind, string target, string? text, JsonObject? part = null)
    {
        var reply = new JsonObject { ["kind"] = kind, ["target"] = target, ["text"] = text };
        if (part is not null)
        {
            reply["part"] = part;
        }

        return reply;
    }

    private Task<HttpResponseMessage> SendAsync(params JsonObject[] replies) =>
        PostAsync(new JsonObject { ["revision"] = Revision, ["replies"] = new JsonArray([.. replies]) }.ToJsonString());

    private async Task<HttpResponseMessage> PostAsync(string body)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using (var read = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, $"/api/plans/{id}"), secret)))
        {
            // Precondition: the plan is served at revision 31, waiting for A1, so every answer comes from the reply rules.
            var plan = JsonNode.Parse(await read.Content.ReadAsStringAsync())!["plan"]!;
            Assert.Equal((Revision, "approval", "A1"), ((int)plan["revision"]!, (string)plan["waitingFor"]!["kind"]!, (string)plan["waitingFor"]!["approval"]!));
        }

        return await SubmitAsync(client, secret, body);
    }

    private async Task<HttpResponseMessage> PostCurrentAsync(string body)
    {
        using var client = app.CreateLocalClient();
        return await SubmitAsync(client, await app.SignInAsync(client), body);
    }

    private async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string secret, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{id}/replies") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();

    private static async Task Eventually(Func<bool> condition)
    {
        for (var tries = 0; tries < 100 && !condition(); tries++)
        {
            await Task.Delay(50);
        }

        Assert.True(condition());
    }
}
