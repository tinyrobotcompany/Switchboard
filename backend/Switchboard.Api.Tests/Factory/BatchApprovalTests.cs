using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Factory;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Plans;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Factory;

/// <summary>
/// Approving a batch at A6 in the Plan tab, server side: the reply <c>approveBatch</c>, the batch record it creates and
/// the batch read (docs/rules/BA-batch-approval.md BA1 to BA25, agreed with Simon on 2026-12-28, format agreed with plan
/// mode on #244). The plan fixture waits for A6 at revision 41 under workflow standard 4, in tinyrobotcompany/Switchboard,
/// where #12, #14 and #15 are Ready and #13 is in progress.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class BatchApprovalTests : BatchStarterTestBase
{
    private const string Plan = "coding-factory";
    private const int Revision = 41;
    private const string Record41 = "coding-factory-A6-r41";
    private const string Notice = "Simon replied in the Plan tab. Read the plan state file.";
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string PlannerSession = "0b0b0b0b-1111-4222-8333-444444444444";
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private readonly string folder;

    public BatchApprovalTests()
    {
        folder = GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git");
        state.AddFixture("batch/coding-factory", Plan);
        File.Copy(Fixture("workflows/standard-4.json"), Path.Combine(state.Workflows, "standard-4.json"), overwrite: true);
        ChangePlan(plan =>
        {
            plan["repository"]!["path"] = folder;
            plan["planner"]!["terminal"] = Planner;
        });
        state.WriteStart(Plan, Planner);
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, folder, Start, SessionId: PlannerSession));
        app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(AttentionKind.Finished, null)));
    }

    private string Replies => Path.Combine(state.Plans, Plan, "replies");

    private string[] ReplyFiles() => Directory.Exists(Replies) ? [.. Directory.EnumerateFileSystemEntries(Replies).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    private static string Fixture(string relative) => Switchboard.Api.Tests.Plans.PlanStateFolder.Fixture(relative);

    private void ChangePlan(Action<JsonObject> change)
    {
        var plan = state.ReadPlan(Plan);
        change(plan);
        state.WritePlan(Plan, plan);
    }

    private string[] Notices() => [.. terminals.Lines.Where(line => line.Line == Notice).Select(line => line.Terminal)];


    private Task<HttpResponseMessage> ApproveAsync(params int[] issues) =>
        SendAsync(new JsonObject { ["revision"] = Revision, ["issues"] = new JsonArray([.. issues.Select(issue => (JsonNode)issue)]) }.ToJsonString(), "batch");

    private async Task<HttpResponseMessage> SendAsync(string body, string to = "replies")
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{Plan}/{to}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> ReadBatchesAsync(bool signedIn = true)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/plans/{Plan}/batches");
        if (signedIn)
        {
            request = SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length > 0 ? JsonNode.Parse(text) : null);
    }

    private async Task<JsonNode> ReadBoardAsync()
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/board") { Content = new StringContent($$"""{"repo":"{{Repo}}"}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(request, await app.SignInAsync(client)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();

    private void AssertNothingWritten()
    {
        Assert.Empty(ReplyFiles());
        Assert.Empty(BatchFiles());
        Assert.Empty(Notices());
        AssertNothingStarted();
    }

    // ---- BA15, BA18: the approval ----

    [Fact]
    public async Task Approving_A6_creates_the_batch_record_then_the_reply_and_tells_the_planner() // BA15, BA18, BS1, BS2
    {
        using var response = await ApproveAsync(14, 12, 15);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([Record41 + ".json"], BatchFiles());
        var record = ReadBatch(Record41);
        Assert.Equal(1, (int)record["schemaVersion"]!);
        Assert.Equal(Record41, (string)record["name"]!);
        Assert.Equal(Plan, (string)record["plan"]!);
        Assert.Equal(Repo, (string)record["repository"]!);
        Assert.Equal(Start, DateTimeOffset.Parse((string)record["approvedAt"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(record["paused"]);
        Assert.Equal([14, 12, 15], record["issues"]!.AsArray().Select(entry => (int)entry!["issue"]!)); // Simon's order.
        Assert.All(record["issues"]!.AsArray(), entry =>
        {
            Assert.Equal("waiting", (string)entry!["state"]!);
            Assert.Null(entry["reason"]);
            Assert.Null(entry["terminal"]);
        });
        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(Batches));
        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(Path.Combine(Batches, Record41 + ".json")));

        Assert.Equal(["A6-r41.json"], ReplyFiles());
        var reply = JsonNode.Parse(File.ReadAllText(Path.Combine(Replies, "A6-r41.json")))!;
        Assert.Equal(("approveBatch", "A6", Revision), ((string)reply["kind"]!, (string)reply["target"]!, (int)reply["revision"]!));
        Assert.Equal([14, 12, 15], reply["issues"]!.AsArray().Select(issue => (int)issue!));
        Assert.Null(reply["text"]);
        Assert.Equal([Planner], Notices()); // APB12: the fixed notice line, once.
        AssertNothingStarted(); // The approval starts nothing itself; the starter does (BS).

        await RoundAsync();
        Assert.Equal([14], StartedIssues()); // The record is one the starter accepts: Simon's first issue starts.
    }

    [Fact]
    public async Task Twenty_issues_may_be_approved() // BA15, BA25 (c)
    {
        var issues = Enumerable.Range(100, 20).ToArray(); // None of them is #13, which a draft pull request takes.
        FakeGh(loggedIn: true, issues: ReadyIssues(issues));

        using var response = await ApproveAsync(issues);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(20, ReadBatch(Record41)["issues"]!.AsArray().Count);
    }

    [Fact]
    public async Task The_approval_reads_the_board_again_for_itself() // BA17
    {
        Assert.Empty(Calls()); // Precondition: no board read yet.

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, Calls().Length); // The issue list and the pull request list (FB20).
        Assert.All(Calls(), call => Assert.Contains(Repo, call, StringComparison.Ordinal));
    }

    // ---- BA1, BA2: only under workflow standard 4 or later ----

    [Theory]
    [InlineData("standard", 1)]
    [InlineData("standard", 3)]
    [InlineData("custom", 9)]
    public async Task Under_another_workflow_A6_is_not_given_by_a_batch(string name, int version) // BA2
    {
        var workflow = JsonNode.Parse(File.ReadAllText(Fixture("workflows/standard-1.json")))!.AsObject();
        workflow["name"] = name;
        workflow["version"] = version;
        File.WriteAllText(Path.Combine(state.Workflows, $"{name}-{version}.json"), workflow.ToJsonString());
        ChangePlan(plan => plan["workflow"] = new JsonObject { ["name"] = name, ["version"] = version });

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This approval cannot be given here yet.", await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task Under_an_older_workflow_A6_is_still_approved_as_today() // BA2
    {
        ChangePlan(plan => plan["workflow"] = new JsonObject { ["name"] = "standard", ["version"] = 1 });

        using var response = await SendAsync($$"""{"revision":{{Revision}},"replies":[{"kind":"approve","target":"A6","text":null}]}""");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["A6-r41.json"], ReplyFiles());
        Assert.Empty(BatchFiles()); // A plain approve never makes a batch.
    }

    [Fact]
    public async Task Under_standard_4_a_plain_approve_of_A6_is_refused() // BA2, BA15
    {
        using var response = await SendAsync($$"""{"revision":{{Revision}},"replies":[{"kind":"approve","target":"A6","text":null}]}""");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A6 is given by choosing the issues to build.", await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task Requesting_changes_at_A6_starts_nothing() // BA11
    {
        using var response = await SendAsync($$"""{"revision":{{Revision}},"replies":[{"kind":"requestChanges","target":"A6","text":"Build #14 first"}]}""");
        await RoundAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["A6-r41.json"], ReplyFiles());
        Assert.Empty(BatchFiles());
        AssertNothingStarted();
    }

    // ---- BA15: the reply's shape ----

    public static TheoryData<string, string, HttpStatusCode, string> BadBatches() => new()
    {
        { "no issue", """{"revision":41,"issues":[]}""", HttpStatusCode.Conflict, "a batch holds 1 to 20 issues" },
        { "21 issues", $$"""{"revision":41,"issues":[{{string.Join(',', Enumerable.Range(1, 21))}}]}""", HttpStatusCode.Conflict, "a batch holds 1 to 20 issues" },
        { "an issue twice", """{"revision":41,"issues":[12,14,12]}""", HttpStatusCode.Conflict, "#12 is in the batch twice" },
        { "issue 0", """{"revision":41,"issues":[0]}""", HttpStatusCode.Conflict, "an issue number is a whole number from 1 to 999999999" },
        { "issue 1000000000", """{"revision":41,"issues":[1000000000]}""", HttpStatusCode.Conflict, "an issue number is a whole number from 1 to 999999999" },
        { "issue 2^31", """{"revision":41,"issues":[2147483648]}""", HttpStatusCode.Conflict, "an issue number is a whole number from 1 to 999999999" },
        { "an old revision", """{"revision":40,"issues":[12]}""", HttpStatusCode.Conflict, "the plan has moved on: reload it" },
        { "an issue as a string", """{"revision":41,"issues":["12"]}""", HttpStatusCode.BadRequest, Unreadable },
        { "an issue that is not whole", """{"revision":41,"issues":[12.5]}""", HttpStatusCode.BadRequest, Unreadable },
        { "an issue in exponent form", """{"revision":41,"issues":[1.2e1]}""", HttpStatusCode.BadRequest, Unreadable },
        { "no issues field", """{"revision":41}""", HttpStatusCode.BadRequest, Unreadable },
        { "no revision", """{"issues":[12]}""", HttpStatusCode.BadRequest, Unreadable },
        { "a note", """{"revision":41,"issues":[12],"text":"Go"}""", HttpStatusCode.BadRequest, Unreadable },
        { "a part", """{"revision":41,"issues":[12],"part":{"output":"backlog","id":"x"}}""", HttpStatusCode.BadRequest, Unreadable },
        { "not an object", """[12]""", HttpStatusCode.BadRequest, Unreadable },
    };

    [Theory]
    [MemberData(nameof(BadBatches))]
    public async Task A_bad_batch_approval_is_refused_and_writes_nothing(string what, string body, HttpStatusCode status, string error) // BA15, BA25 (a)
    {
        using var response = await SendAsync(body, "batch");

        Assert.True(status == response.StatusCode, what);
        Assert.Equal(error, await ErrorOf(response));
        AssertNothingWritten();
        Assert.Empty(Calls()); // Refused before the board is read.

        using var good = await ApproveAsync(12); // And the refusal left nothing in the way of a good approval.
        Assert.Equal(HttpStatusCode.Created, good.StatusCode);
    }

    [Theory]
    [InlineData("""{"kind":"approveBatch","target":"A6","text":null,"issues":[12]}""", HttpStatusCode.Conflict, "A6 is given by choosing the issues to build.")]
    [InlineData("""{"kind":"comment","target":"A6","text":"x","issues":[12]}""", HttpStatusCode.BadRequest, Unreadable)]
    public async Task The_replies_endpoint_never_approves_a_batch(string reply, HttpStatusCode status, string error) // BA15
    {
        using var response = await SendAsync($$"""{"revision":{{Revision}},"replies":[{{reply}}]}""");

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(error, await ErrorOf(response));
        AssertNothingWritten();
        using var comment = await SendAsync($$"""{"revision":{{Revision}},"replies":[{"kind":"comment","target":"A6","text":"Looks right"}]}""");
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode); // Comments on A6 still go there.
    }

    [Fact]
    public async Task A_plan_that_waits_for_another_approval_cannot_be_approved_as_a_batch() // BA15
    {
        ChangePlan(plan =>
        {
            plan["waitingFor"] = null;
            plan["steps"]!.AsArray().Single(step => (string)step!["id"]! == "S11")!["status"] = "working";
        });

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("the plan is not waiting for A6", await ErrorOf(response));
        AssertNothingWritten();
    }

    // ---- BA17: checked again before anything is written ----

    [Theory]
    [InlineData(13, "#13 is no longer Ready. Read the board again.")]
    [InlineData(99, "#99 is not an open issue of tinyrobotcompany/Switchboard. Read the board again.")]
    public async Task An_issue_that_is_not_Ready_now_refuses_the_whole_approval(int issue, string error) // BA17, BA13
    {
        using var response = await ApproveAsync(12, issue, 14);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(error, await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task A_board_cut_short_refuses_the_approval() // BA17, BA6
    {
        FakeGh(loggedIn: true, issues: ReadyIssues([.. Enumerable.Range(1, 200)]));

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The board shows only the first 200 issues, so A6 cannot be given here.", await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task A_board_that_cannot_be_read_refuses_the_approval_in_the_boards_words() // BA17, BA4
    {
        FakeGh(loggedIn: false);

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(LoggedOut, await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task A_repository_with_no_known_folder_refuses_the_approval() // BA17, BA6
    {
        var other = GitFolder("elsewhere", "https://github.com/tinyrobotcompany/Elsewhere.git");
        ChangePlan(plan => plan["repository"]!["path"] = other);

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Switchboard knows no folder of tinyrobotcompany/Switchboard, so no Agent in Chief can start there.", await ErrorOf(response));
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("waiting", "TinyRobotCompany/switchboard")]
    [InlineData("starting", Repo)]
    public async Task An_issue_waiting_in_an_unfinished_batch_of_the_repository_refuses_the_approval(string held, string repository) // BA17, BA5
    {
        var terminal = held == "starting" ? Guid.NewGuid().ToString("D") : null;
        WriteBatch(Record([Entry(12, held, terminal: terminal), Entry(15)], name: "other-plan-A6-r2", plan: "other-plan", repo: repository));
        var before = File.ReadAllText(Path.Combine(Batches, "other-plan-A6-r2.json"));

        using var response = await ApproveAsync(14, 12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("#12 is already waiting in a batch.", await ErrorOf(response));
        Assert.Equal(["other-plan-A6-r2.json"], BatchFiles());
        Assert.Equal(before, File.ReadAllText(Path.Combine(Batches, "other-plan-A6-r2.json")));
        Assert.Empty(ReplyFiles());
    }

    [Theory]
    [InlineData("started")]
    [InlineData("failed")]
    [InlineData("skipped")]
    [InlineData("removed")]
    public async Task An_issue_past_waiting_in_another_batch_does_not_refuse_the_approval(string past) // BA17 (only waiting and starting hold an issue)
    {
        var terminal = past is "started" or "failed" ? Guid.NewGuid().ToString("D") : null;
        WriteBatch(Record([Entry(12, past, reason: past == "started" ? null : "why", terminal: terminal)], name: "other-plan-A6-r2", plan: "other-plan"));

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_batch_record_that_cannot_be_read_refuses_the_approval() // BA17, BS3, BS11
    {
        Directory.CreateDirectory(Batches);
        File.WriteAllText(Path.Combine(Batches, "other-plan-A6-r2.json"), "{\"schemaVersion\":1,");

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A batch of this repository cannot be read, so A6 cannot be given now.", await ErrorOf(response));
        Assert.Equal(["other-plan-A6-r2.json"], BatchFiles());
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task The_approval_waits_for_the_start_lock_and_writes_nothing_before_it() // BA17, BA18, BA25 (f)
    {
        var gate = app.Get<RunStartLock>().Gate;
        await gate.WaitAsync();
        Task<HttpResponseMessage> sending;
        try
        {
            sending = ApproveAsync(12);
            await Task.Delay(500);
            Assert.False(sending.IsCompleted); // Held behind a start or a board read.
            Assert.Empty(BatchFiles());
            Assert.Empty(ReplyFiles());
        }
        finally
        {
            gate.Release();
        }

        using var response = await sending;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ---- BA18, BS19: the reply first, then the record; a record counts only with its reply ----

    [Fact]
    public async Task A_record_left_without_its_reply_is_replaced_by_the_next_approval() // BA18, BS1, BS19
    {
        // Not a batch, since its reply is not there, and nothing happened in it, so the approval writes over it.
        WriteBatch(Record([Entry(15)], name: Record41, plan: Plan), reply: false);

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([12], ReadBatch(Record41)["issues"]!.AsArray().Select(entry => (int)entry!["issue"]!));
        Assert.Equal("waiting", StateOf(12, Record41));
        Assert.Equal(["A6-r41.json"], ReplyFiles());
    }

    [Theory]
    [InlineData("starting")]
    [InlineData("started")]
    [InlineData("failed")]
    public async Task A_record_left_without_its_reply_in_which_something_happened_is_never_overwritten(string what) // BA18, BS19
    {
        var path = WriteBatch(Record([Entry(15, what, reason: what == "failed" ? "x" : null, terminal: Guid.NewGuid().ToString("D"))], name: Record41, plan: Plan), reply: false);
        var before = File.ReadAllText(path);

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A6 is already answered.", await ErrorOf(response));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(ReplyFiles());
    }

    [Fact]
    public async Task A_done_folder_that_is_a_link_gives_no_record_its_reply() // BS19
    {
        var record = Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan");
        WriteBatch(record, reply: false);
        WriteReply(record);
        var elsewhere = Path.Combine(state.Root, "elsewhere-done");
        Directory.Move(Path.Combine(state.Plans, "other-plan", "replies"), elsewhere);
        Directory.CreateDirectory(Path.Combine(state.Plans, "other-plan", "replies"));
        Directory.CreateSymbolicLink(Path.Combine(state.Plans, "other-plan", "replies", "done"), elsewhere);

        Assert.Empty((await ReadBoardAsync())["inBatch"]!.AsArray());
    }

    [Theory]
    [InlineData("no reply")]
    [InlineData("A6 answered another way")]
    [InlineData("a reply for other issues")]
    [InlineData("the plan archived")]
    public async Task A_record_without_its_approveBatch_reply_starts_nothing_holds_nothing_and_is_not_listed(string why) // BS19, BA5, BA20, BA21
    {
        var record = Record([Entry(12)], name: "coding-factory-A6-r30", plan: Plan);
        WriteBatch(record, reply: false);
        switch (why)
        {
            case "A6 answered another way":
                WriteReply(record, kind: "requestChanges");
                break;
            case "a reply for other issues":
                WriteReply(Record([Entry(14)], name: "coding-factory-A6-r30", plan: Plan));
                break;
            case "the plan archived":
                WriteReply(record);
                var archive = Path.Combine(state.Root, "archive", "plans", Plan);
                Directory.CreateDirectory(archive);
                Directory.Move(Replies, Path.Combine(archive, "replies"));
                break;
        }

        await RoundAsync();

        AssertNothingStarted();
        Assert.Empty((await ReadBoardAsync())["inBatch"]!.AsArray());
        Assert.Empty((await ReadBatchesAsync()).Body!["batches"]!.AsArray());
        Assert.Null(Assert.Single(await ReadPlanListAsync(), entry => (string?)entry!["plan"]!["id"] == Plan)!["batch"]);
    }

    [Theory]
    [InlineData("replies")]
    [InlineData("replies/done")]
    public async Task A_record_with_its_reply_holds_its_issues(string folder) // BS19, BA5, BA17
    {
        var record = Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan"); // Another plan: its reply is not this A6's.
        WriteBatch(record, reply: false);
        WriteReply(record, folder);

        Assert.Equal([12], (await ReadBoardAsync())["inBatch"]!.AsArray().Select(n => (int)n!));
        using var response = await ApproveAsync(12);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("#12 is already waiting in a batch.", await ErrorOf(response));
    }

    [Fact]
    public async Task A_batches_folder_that_cannot_be_read_breaks_no_plan_read() // BA20, BA21, BA5, BA17
    {
        Directory.CreateDirectory(Batches, OwnerOnlyFolder);
        File.SetUnixFileMode(Batches, UnixFileMode.None);
        try
        {
            var entry = Assert.Single(await ReadPlanListAsync(), plan => (string?)plan!["plan"]!["id"] == Plan);
            Assert.Equal("""{"name":"","unreadable":true}""", entry!["batch"]!.ToJsonString()); // BA21: the card says so.
            Assert.Empty((await ReadBoardAsync())["inBatch"]!.AsArray());

            var (status, body) = await ReadBatchesAsync();
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("Could not read the batches.", (string?)body!["error"]);

            using var response = await ApproveAsync(12);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("A batch of this repository cannot be read, so A6 cannot be given now.", await ErrorOf(response));
            Assert.Empty(ReplyFiles());
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }
    }

    [Fact]
    public async Task A_record_that_cannot_be_written_takes_the_reply_away_so_A6_can_be_given_again() // BA18
    {
        Directory.CreateDirectory(Batches, OwnerOnlyFolder);
        File.SetUnixFileMode(Batches, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            using var response = await ApproveAsync(12);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("Switchboard could not save the approval. Try again.", await ErrorOf(response));
            Assert.Empty(ReplyFiles());
            Assert.Empty(Notices());
            Assert.Empty(BatchFiles());
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }

        using var again = await ApproveAsync(12);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.Equal(["A6-r41.json"], ReplyFiles());
    }

    [Fact]
    public async Task A_plan_folder_that_cannot_be_read_stops_only_its_own_batch() // BS19, FR16
    {
        var record = Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan");
        WriteBatch(record);
        var other = Path.Combine(state.Plans, "other-plan");
        File.SetUnixFileMode(other, UnixFileMode.None);
        try
        {
            using var response = await ApproveAsync(14); // Another issue: neither refused as unreadable nor held.
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.DoesNotContain((await ReadBoardAsync())["inBatch"]!.AsArray(), n => (int)n! == 12);
        }
        finally
        {
            File.SetUnixFileMode(other, OwnerOnlyFolder);
        }
    }

    [Fact]
    public async Task A_pipe_where_the_reply_goes_never_blocks_a_read() // BS19, BS15
    {
        WriteBatch(Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan"), reply: false);
        var replies = Path.Combine(state.Plans, "other-plan", "replies");
        Directory.CreateDirectory(replies);
        using (var mkfifo = System.Diagnostics.Process.Start("mkfifo", Path.Combine(replies, "A6-r2.json")))
        {
            await mkfifo.WaitForExitAsync();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        var board = await ReadBoardAsync().WaitAsync(TimeSpan.FromSeconds(30)); // TT5: a wait for what does happen.

        Assert.Empty(board["inBatch"]!.AsArray());
    }

    [Fact]
    public async Task A_record_without_its_reply_still_stops_its_started_issue_from_starting_twice() // BS19, BS11
    {
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))], name: "other-plan-A6-r2", plan: "other-plan"), reply: false);
        WriteBatch(Record([Entry(12)], name: Record41, plan: Plan)); // Another batch, with its reply, waiting for #12.

        await RoundAsync();

        Assert.DoesNotContain(12, StartedIssues());
        Assert.Equal("skipped", StateOf(12, Record41));
    }

    [Fact]
    public async Task A_record_without_its_reply_holds_and_settles_the_issue_it_is_starting() // BS19, BS6, BA5
    {
        WriteBatch(Record([Entry(12, "starting", terminal: Guid.NewGuid().ToString("D")), Entry(14)], name: "other-plan-A6-r2", plan: "other-plan"), reply: false);

        Assert.Equal([12], (await ReadBoardAsync())["inBatch"]!.AsArray().Select(n => (int)n!)); // #14 is free, #12 is still held.

        await RoundAsync();

        Assert.Equal("failed", StateOf(12, "other-plan-A6-r2")); // Its terminal never appeared: settled as for any batch.
        Assert.Equal("waiting", StateOf(14, "other-plan-A6-r2"));
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_plan_folder_that_is_a_link_gives_no_record_its_reply() // BS19
    {
        var record = Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan");
        WriteBatch(record, reply: false);
        WriteReply(record); // In plans/other-plan/replies,
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.Move(Path.Combine(state.Plans, "other-plan"), elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(state.Plans, "other-plan"), elsewhere); // then reached only through a link.

        Assert.Empty((await ReadBoardAsync())["inBatch"]!.AsArray());
    }

    [Fact]
    public async Task A_reply_that_cannot_be_created_writes_no_record() // BA18, BA25 (e)
    {
        Directory.CreateDirectory(Replies);
        File.SetUnixFileMode(Replies, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            using var response = await ApproveAsync(12);

            Assert.False(response.IsSuccessStatusCode);
            Assert.Empty(BatchFiles());
            Assert.Empty(Notices());
        }
        finally
        {
            File.SetUnixFileMode(Replies, OwnerOnlyFolder);
        }

        await RoundAsync();
        AssertNothingStarted();
        using var again = await ApproveAsync(12); // Nothing was left behind: the same approval now goes through.
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.Equal([Record41 + ".json"], BatchFiles());
    }

    [Fact]
    public async Task Two_approvals_at_once_make_one_batch() // BA25 (f)
    {
        var first = ApproveAsync(12, 14);
        var second = ApproveAsync(15);
        using var one = await first;
        using var two = await second;

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { one.StatusCode, two.StatusCode }.Order());
        Assert.Equal([Record41 + ".json"], BatchFiles());
        Assert.Equal(["A6-r41.json"], ReplyFiles());
        Assert.Equal([Planner], Notices());
    }

    [Fact]
    public async Task A_batch_reply_put_in_the_plan_folder_by_anything_else_starts_nothing() // BA19, BS1
    {
        Directory.CreateDirectory(Replies);
        File.WriteAllText(Path.Combine(Replies, "A6-r41.json"),
            $$"""{"schemaVersion":1,"planId":"{{Plan}}","revision":41,"at":"2026-12-28T09:00:00Z","source":"tab","kind":"approveBatch","target":"A6","text":null,"part":null,"issues":[12]}""");

        await RoundAsync();

        Assert.Empty(BatchFiles());
        AssertNothingStarted();
    }

    [Fact]
    public async Task The_approval_never_writes_the_plan_state() // BA19
    {
        var before = File.ReadAllText(state.PlanFile(Plan));

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(before, File.ReadAllText(state.PlanFile(Plan)));
    }

    // ---- BA20: the batch read ----

    [Fact]
    public async Task The_plans_batches_are_read_newest_first_with_titles_from_the_last_board_read() // BA20
    {
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D")), Entry(13, "skipped", reason: "#13 is not Ready.")],
            name: "coding-factory-A6-r30", plan: Plan, approvedAt: "2026-12-20T08:00:00.0000000+00:00"));
        WriteBatch(Record([Entry(14), Entry(15)], name: "coding-factory-A6-r35", plan: Plan, approvedAt: "2026-12-27T08:00:00.0000000+00:00",
            paused: new JsonObject { ["at"] = Start.ToString("O"), ["reason"] = "Its Agent in Chief ended within a minute." }));
        WriteBatch(Record([Entry(12)], name: "other-plan-A6-r1", plan: "other-plan"));
        await ReadBoardAsync(); // A board read of the repository gives the titles.

        var (status, body) = await ReadBatchesAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        var batches = body!["batches"]!.AsArray();
        Assert.Equal(["coding-factory-A6-r35", "coding-factory-A6-r30"], batches.Select(batch => (string)batch!["name"]!));
        var newest = batches[0]!;
        Assert.Equal("Its Agent in Chief ended within a minute.", (string)newest["paused"]!["reason"]!);
        Assert.Equal(
            """[{"issue":14,"title":"Also ready","state":"waiting","reason":null},{"issue":15,"title":"Ready too","state":"waiting","reason":null}]""",
            newest["issues"]!.ToJsonString());
        Assert.Equal("#13 is not Ready.", (string)batches[1]!["issues"]![1]!["reason"]!);
    }

    [Fact]
    public async Task Titles_are_null_until_the_repository_is_read() // BA20
    {
        WriteBatch(Record([Entry(14)], name: "coding-factory-A6-r35", plan: Plan));

        var (_, body) = await ReadBatchesAsync();

        Assert.Null(body!["batches"]![0]!["issues"]![0]!["title"]);
    }

    [Fact]
    public async Task A_record_that_is_refused_is_listed_by_name_only() // BA20, BS3
    {
        Directory.CreateDirectory(Batches);
        File.WriteAllText(Path.Combine(Batches, "coding-factory-A6-r35.json"), "{\"schemaVersion\":1,");

        var (status, body) = await ReadBatchesAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""[{"name":"coding-factory-A6-r35","unreadable":true}]""", body!["batches"]!.ToJsonString());
    }

    [Fact]
    public async Task Every_string_of_the_batch_read_is_masked() // BA20
    {
        const string token = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";
        WriteBatch(Record([Entry(14, "skipped", reason: $"Refused {token}")], name: "coding-factory-A6-r35", plan: Plan));
        FakeGh(loggedIn: true, issues: Issues.Replace("Also ready", $"Also ready {token}", StringComparison.Ordinal));
        await ReadBoardAsync();

        var (_, body) = await ReadBatchesAsync();

        var text = body!.ToJsonString();
        Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        Assert.Contains("[hidden]", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_batch_read_needs_the_session_cookie_and_writes_nothing() // BA20, BA25 (a)
    {
        WriteBatch(Record([Entry(14)], name: "coding-factory-A6-r35", plan: Plan));
        var before = File.ReadAllText(Path.Combine(Batches, "coding-factory-A6-r35.json"));

        var (status, _) = await ReadBatchesAsync(signedIn: false);
        var (signedIn, body) = await ReadBatchesAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(HttpStatusCode.OK, signedIn);
        Assert.Single(body!["batches"]!.AsArray());
        Assert.Equal(before, File.ReadAllText(Path.Combine(Batches, "coding-factory-A6-r35.json")));
        Assert.Empty(Calls()); // Reading batches never reads GitHub.
    }

    [Fact]
    public async Task An_unknown_plan_has_no_batches_to_read() // BA20
    {
        Assert.Equal(HttpStatusCode.OK, (await ReadBatchesAsync()).Status); // Precondition: a known plan has its batches read.
        using var client = app.CreateLocalClient();
        var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans/no-such-plan/batches"), await app.SignInAsync(client));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Review findings on #263 (BA17, BA18, BS19, BS20, FR16) ----

    [Fact]
    public async Task A_single_start_waits_while_a_batch_record_cannot_be_read() // FR16, BS3
    {
        Directory.CreateDirectory(Batches);
        File.WriteAllText(Path.Combine(Batches, "other-plan-A6-r2.json"), "{\"schemaVersion\":1,");
        using var client = app.CreateLocalClient();
        var cookie = await app.SignInAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/runs") { Content = new StringContent($$"""{"repo":"{{Repo}}","issue":12}""", System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(request, cookie));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A batch cannot be read, so #12 cannot be started now.", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
        AssertNothingStarted();
    }

    [Fact]
    public async Task An_issue_with_an_Agent_in_Chief_going_refuses_the_approval() // BA17, FR9
    {
        RunRecord(Guid.NewGuid().ToString("D"), 12, listed: true); // Started on its own a moment ago; still Ready on the board.

        using var response = await ApproveAsync(14, 12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("#12 already has an Agent in Chief. Look in Sessions.", await ErrorOf(response));
        Assert.Empty(ReplyFiles());
        Assert.Empty(BatchFiles());
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task Terminals_that_cannot_be_listed_refuse_the_approval() // BA17
    {
        terminals.ListFailure = new InvalidOperationException("tmux is not answering");

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Switchboard could not check the running Agents in Chief, so A6 cannot be given now.", await ErrorOf(response));
        AssertNothingWritten();
    }

    [Fact]
    public async Task An_issue_a_batch_holds_is_not_started_on_its_own() // FR16, BA5
    {
        WriteBatch(Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan"));
        using var client = app.CreateLocalClient();
        var cookie = await app.SignInAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/runs") { Content = new StringContent($$"""{"repo":"{{Repo}}","issue":12}""", System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(request, cookie));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("#12 is waiting in a batch.", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_batch_record_the_starter_writes_tells_open_pages_its_plan_changed() // BS20, BA21
    {
        var catalog = app.Get<PlanCatalog>();
        _ = app.Server;
        await Eventually(() => catalog.Find(Plan) is not null, "the plan to be read");
        WriteBatch(Record([Entry(12)], name: Record41, plan: Plan));
        var before = catalog.Version;

        await RoundAsync(); // Starts #12: the record changes, plan.json does not.

        Assert.Equal([12], StartedIssues());
        Assert.Contains(catalog.ChangesSince(before).Plans, change => change.Id == Plan);
    }

    [Fact]
    public async Task An_approval_tells_open_pages_its_plan_changed() // BS20, BA21
    {
        var catalog = app.Get<PlanCatalog>();
        _ = app.Server;
        await Eventually(() => catalog.Find(Plan) is not null, "the plan to be read");
        var before = catalog.Version;

        using var response = await ApproveAsync(12);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains(catalog.ChangesSince(before).Plans, change => change.Id == Plan);
    }

    // ---- BA21: the plan list sums up the newest batch ----

    [Fact]
    public async Task The_plan_list_sums_up_the_plans_newest_batch() // BA21
    {
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))], name: "coding-factory-A6-r30", plan: Plan, approvedAt: "2026-12-20T08:00:00.0000000+00:00"));
        WriteBatch(Record([Entry(14, "failed", reason: "x", terminal: Guid.NewGuid().ToString("D")), Entry(15), Entry(12)], name: "coding-factory-A6-r35", plan: Plan,
            approvedAt: "2026-12-27T08:00:00.0000000+00:00", paused: new JsonObject { ["at"] = Start.ToString("O"), ["reason"] = "Its Agent in Chief ended within a minute." }));

        var entries = await ReadPlanListAsync();

        Assert.Equal(
            """{"name":"coding-factory-A6-r35","issues":3,"counts":{"waiting":2,"failed":1},"paused":"Its Agent in Chief ended within a minute."}""",
            entries.Single(entry => (string)entry!["plan"]!["id"]! == Plan)!["batch"]!.ToJsonString());
    }

    [Fact]
    public async Task A_plan_with_a_batch_record_that_cannot_be_read_says_so_in_the_list() // BA21, BS3 (review on #264)
    {
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))], name: "coding-factory-A6-r30", plan: Plan, approvedAt: "2026-12-20T08:00:00.0000000+00:00"));
        Directory.CreateDirectory(Batches);
        File.WriteAllText(Path.Combine(Batches, "coding-factory-A6-r35.json"), "{\"schemaVersion\":1,");
        File.WriteAllText(Path.Combine(Batches, "other-plan-A6-r2.json"), "{\"schemaVersion\":1,"); // Another plan's.

        var entries = await ReadPlanListAsync();

        Assert.Equal("""{"name":"coding-factory-A6-r35","unreadable":true}""",
            entries.Single(entry => (string)entry!["plan"]!["id"]! == Plan)!["batch"]!.ToJsonString());
    }

    [Fact]
    public async Task A_plan_without_a_batch_has_none_in_the_list() // BA21
    {
        var entries = await ReadPlanListAsync();

        var listed = entries.Single(entry => (string)entry!["plan"]!["id"]! == Plan)!.AsObject();
        Assert.True(listed.ContainsKey("batch")); // Said as null, so the page never mistakes an older server for "none".
        Assert.Null(listed["batch"]);
    }

    private async Task<JsonArray> ReadPlanListAsync()
    {
        using var client = app.CreateLocalClient();
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), await app.SignInAsync(client)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray();
    }

    // ---- BA5: the board says which issues already wait in a batch ----

    [Fact]
    public async Task The_board_lists_the_issues_held_by_unfinished_batches() // BA5
    {
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D")), Entry(14, "starting", terminal: Guid.NewGuid().ToString("D")), Entry(15)],
            name: "other-plan-A6-r2", plan: "other-plan"));
        WriteBatch(Record([Entry(13, "removed", reason: "out")], name: "other-plan-A6-r3", plan: "other-plan"));

        var board = await ReadBoardAsync();

        Assert.Equal([14, 15], board["inBatch"]!.AsArray().Select(issue => (int)issue!).Order());
    }

    private static string ReadyIssues(IEnumerable<int> numbers) => new JsonArray([.. numbers.Select(number => (JsonNode)new JsonObject
    {
        ["number"] = number,
        ["title"] = $"Issue {number}",
        ["labels"] = new JsonArray(),
        ["body"] = "## Acceptance criteria\n- [ ] ok\n",
        ["url"] = $"https://github.com/tinyrobotcompany/Switchboard/issues/{number}",
    })]).ToJsonString();
}
