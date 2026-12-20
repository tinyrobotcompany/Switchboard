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
/// #171: <c>POST /api/plans/{id}/replies</c> saves Simon's answers from the Plan tab as reply files (contract "Replies",
/// ADR-0013) and tells the planner with one fixed line (ADR-0011). Rules R1–R4 and boundaries 1–2 of
/// rules-173-171.md, agreed with Simon before these tests.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanReplyTests : IDisposable
{
    private const string Notice = "Simon replied in the Plan tab. Read the plan state file.";
    private const string Planner = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";
    private const string PlannerSession = "0b0b0b0b-1111-4222-8333-444444444444";
    private const string Other = "7a2d2c8f-3f5a-4d66-8e9b-4a2a2f1fab02";
    private const string OtherSession = "0c0c0c0c-1111-4222-8333-555555555555";
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;
    private readonly string id;

    public PlanReplyTests()
    {
        factory = new SwitchboardFactory(state.Root);
        app = new TerminalsApp(factory, terminals);
        id = state.AddFixture("good/plant-care-s3"); // Revision 7, waiting for answers in S3; Q-07 to Q-10 are open.
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = Planner;
        state.WritePlan(id, plan);
        state.WriteStart(id, Planner); // Switchboard started it, in this terminal.
        Directory.Delete(Path.Combine(state.Plans, id, "replies"), recursive: true); // The fixture's own pending reply; each test sets its own.
        terminals.Listed.Add(new OwnedTerminal(Planner, AgentKind.ClaudeCode, "/p/plant-care", DateTimeOffset.UnixEpoch, SessionId: PlannerSession));
        Waiting(AttentionKind.Finished); // The planner has asked its questions and waits.
    }

    private string Replies => Path.Combine(state.Plans, id, "replies");

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    [Fact]
    public async Task A_send_writes_one_private_reply_file_per_question_for_the_revision_Simon_saw()
    {
        using var response = await SendAsync(7, Answer("Q-07", "iPhone only"), Reply("notApplicable", "Q-08", "No backend"), Reply("later", "Q-09", null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Replies));
        Assert.Equal(["Q-07-r7.json", "Q-08-r7.json", "Q-09-r7.json"], Directory.EnumerateFileSystemEntries(Replies).Select(Path.GetFileName).Order());
        foreach (var file in Directory.EnumerateFiles(Replies))
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }

        var written = JsonNode.Parse(File.ReadAllText(Path.Combine(Replies, "Q-07-r7.json")))!.AsObject();
        Assert.Equal(["schemaVersion", "planId", "revision", "at", "source", "kind", "target", "text", "part"], written.Select(p => p.Key));
        Assert.Equal((1, id, 7, "tab", "answer", "Q-07", "iPhone only"),
            ((int)written["schemaVersion"]!, (string)written["planId"]!, (int)written["revision"]!, (string)written["source"]!,
             (string)written["kind"]!, (string)written["target"]!, (string)written["text"]!));
        Assert.Null(written["part"]);
        Assert.True(DateTimeOffset.TryParse((string)written["at"]!, out _));
        Assert.Null(JsonNode.Parse(File.ReadAllText(Path.Combine(Replies, "Q-09-r7.json")))!["text"]);
    }

    public static TheoryData<string, string, HttpStatusCode, string> Refusals() => new()
    {
        { "an old revision", """{"revision":6,"replies":[{"kind":"answer","target":"Q-07","text":"x"}]}""", HttpStatusCode.Conflict, "the plan has moved on: reload it" },
        { "one answered question beside a good one", """{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"x"},{"kind":"answer","target":"Q-01","text":"x"}]}""", HttpStatusCode.Conflict, "Q-01 is already answered" },
        { "a question twice", """{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"x"},{"kind":"later","target":"Q-07","text":null}]}""", HttpStatusCode.BadRequest, "Q-07 is in this send twice." },
        { "an approval while the plan waits for answers (APB7)", """{"revision":7,"replies":[{"kind":"approve","target":"A1","text":null}]}""", HttpStatusCode.Conflict, "the plan is not waiting for A1" },
        { "a target that is a path", """{"revision":7,"replies":[{"kind":"answer","target":"../Q-07","text":"x"}]}""", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
        { "an empty answer", """{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"   "}]}""", HttpStatusCode.BadRequest, "Type an answer to Q-07 first." },
        { "not applicable without a reason", """{"revision":7,"replies":[{"kind":"notApplicable","target":"Q-07","text":null}]}""", HttpStatusCode.BadRequest, "Say why Q-07 does not apply." },
        { "one more question without its text", """{"revision":7,"replies":[{"kind":"moreFollowUps","target":"S4","text":""}]}""", HttpStatusCode.BadRequest, "Type the question you want asked." },
        { "later with text", """{"revision":7,"replies":[{"kind":"later","target":"Q-07","text":"x"}]}""", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
        { "an answer past 4,000 characters", $$"""{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"{{new string('a', 4001)}}"}]}""", HttpStatusCode.BadRequest, "Keep the answer to Q-07 to 4,000 characters." },
        { "a control character", """{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"a\u0007b"}]}""", HttpStatusCode.BadRequest, "Remove the control characters from the answer to Q-07." },
        { "no replies", """{"revision":7,"replies":[]}""", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
        { "more than 64 replies", $$"""{"revision":7,"replies":[{{string.Join(',', Enumerable.Repeat("""{"kind":"later","target":"Q-07","text":null}""", 65))}}]}""", HttpStatusCode.BadRequest, "Send at most 64 answers at a time." },
        { "not JSON", "{ not json", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
        { "a body past 256 KiB", $$"""{"revision":7,"replies":[],"pad":"{{new string('a', 300 * 1024)}}"}""", HttpStatusCode.BadRequest, "Switchboard could not read the request. Reload the page and try again." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refused_send_writes_nothing_and_names_the_problem(string because, string body, HttpStatusCode status, string error)
    {
        using var response = await PostAsync(id, body);

        Assert.True(status == response.StatusCode, because);
        Assert.Equal(error, await ErrorOf(response));
        Assert.False(Directory.Exists(Replies) && Directory.EnumerateFileSystemEntries(Replies).Any(), because);
        Assert.Empty(terminals.Lines);
    }

    [Theory]
    [InlineData("no-such-plan")]
    [InlineData("Plant-Care")]
    [InlineData("_workflows")]
    public async Task A_plan_that_is_not_there_is_not_found(string plan)
    {
        using var response = await PostAsync(plan, """{"revision":7,"replies":[{"kind":"answer","target":"Q-07","text":"x"}]}""");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This plan is no longer there. Reload the page.", await ErrorOf(response));
    }

    [Fact]
    public async Task A_question_whose_reply_file_is_already_there_refuses_the_send_and_removes_only_what_it_wrote()
    {
        // Another tab sent Q-08 for this revision a moment ago.
        Directory.CreateDirectory(Replies);
        var earlier = Path.Combine(Replies, "Q-08-r7.json");
        File.WriteAllText(earlier, "{\"earlier\":true}");

        using var response = await SendAsync(7, Answer("Q-07", "x"), Answer("Q-08", "y"), Answer("Q-09", "z"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Q-08 is already sent: the planner has not read it yet.", await ErrorOf(response)); // R23, checked before writing.
        Assert.Equal(["Q-08-r7.json"], Directory.EnumerateFileSystemEntries(Replies).Select(Path.GetFileName));
        Assert.Equal("{\"earlier\":true}", File.ReadAllText(earlier));
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task Two_sends_of_the_same_answers_at_once_act_once()
    {
        var first = SendAsync(7, Answer("Q-07", "x"));
        var second = SendAsync(7, Answer("Q-07", "x"));

        using var a = await first;
        using var b = await second;

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { a.StatusCode, b.StatusCode }.Order());
        Assert.Single(Directory.EnumerateFiles(Replies));
        Assert.Single(terminals.Lines);
    }

    [Fact]
    public async Task A_replies_folder_that_is_a_link_is_never_written_through()
    {
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Replies, elsewhere);

        using var response = await SendAsync(7, Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Switchboard could not save the answers: the plan's replies folder is not its own.", await ErrorOf(response));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    [Fact]
    public async Task A_planner_waiting_for_input_gets_the_fixed_line_once_and_never_the_answers()
    {
        using var response = await SendAsync(7, Answer("Q-07", "iPhone only"), Answer("Q-08", "Web"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
        Assert.Equal("sent", await NoticeOf(response));
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("at a permission prompt")]
    [InlineData("in a question dialog")] // R8: AskUserQuestion is a selector: Enter would answer it.
    [InlineData("not matched to its session yet")]
    public async Task A_planner_that_is_not_waiting_gets_the_line_once_it_waits_and_only_once(string because)
    {
        switch (because)
        {
            case "busy":
                app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}", new ToolCallStarted("t1", "Bash", "ls")));
                break;
            case "at a permission prompt":
                Waiting(AttentionKind.PermissionPrompt);
                break;
            case "in a question dialog":
                Waiting(AttentionKind.QuestionToSimon);
                break;
            default:
                terminals.Listed[0] = terminals.Listed[0] with { SessionId = null };
                break;
        }

        using var first = await SendAsync(7, Answer("Q-07", "x"));
        using var second = await SendAsync(7, Answer("Q-08", "y"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Created], new[] { first.StatusCode, second.StatusCode });
        Assert.Equal("waiting", await NoticeOf(second));
        await Task.Delay(300);
        Assert.Empty(terminals.Lines);

        terminals.Listed[0] = terminals.Listed[0] with { SessionId = PlannerSession };
        Waiting(AttentionKind.Finished);

        await Eventually(() => terminals.Lines.Count == 1);
        await Task.Delay(300);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }

    [Fact]
    public async Task A_planner_that_has_ended_keeps_the_answers_and_says_so()
    {
        terminals.Listed.Clear();

        using var response = await SendAsync(7, Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("plannerEnded", await NoticeOf(response));
        Assert.Single(Directory.EnumerateFiles(Replies));
        Assert.Empty(terminals.Lines);
    }

    // Rules R5–R9, added after the local review (rules-173-171.md).

    [Fact]
    public async Task Answers_saved_are_reported_as_saved_even_when_the_planner_cannot_be_typed_into_and_it_is_told_later() // R5
    {
        terminals.TypeFailure = _ => new TerminalHostException("send-keys failed");

        using var response = await SendAsync(7, Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("waiting", await NoticeOf(response));
        Assert.Single(Directory.EnumerateFiles(Replies));
        terminals.TypeFailure = null;
        await Eventually(() => terminals.Lines.Count == 1);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }

    [Fact]
    public async Task The_line_goes_only_to_the_terminal_Switchboard_started_the_plan_in_never_one_the_plan_file_names() // R6
    {
        terminals.Listed.Add(new OwnedTerminal(Other, AgentKind.ClaudeCode, "/p/other", DateTimeOffset.UnixEpoch, SessionId: OtherSession));
        Waiting(AttentionKind.Finished, OtherSession);
        var plan = state.ReadPlan(id);
        plan["planner"]!["terminal"] = Other; // plan.json is written by the agent.
        state.WritePlan(id, plan);

        using var response = await SendAsync(7, Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([(Planner, Notice)], terminals.Lines);
    }

    [Fact]
    public async Task A_plan_Switchboard_did_not_start_has_its_answers_saved_and_nothing_typed() // R6
    {
        File.Delete(Path.Combine(state.Root, "planners", $"{id}.json")); // No record: its start.json alone counts for nothing (CP17).

        using var response = await SendAsync(7, Answer("Q-07", "x"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(Directory.EnumerateFiles(Replies));
        await Task.Delay(300);
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task A_send_during_an_archive_of_the_same_plan_waits_for_it_and_never_makes_the_plan_folder_again() // R7
    {
        terminals.ListHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archive = RequestAsync(HttpMethod.Post, $"/api/plans/{id}/archive");
        await terminals.ListWaiting.Task.WaitAsync(TimeSpan.FromSeconds(10)); // The archive holds the plan while it ends its planner.
        var send = SendAsync(7, Answer("Q-07", "x"));
        await Task.Delay(300);
        terminals.ListHold.SetResult();

        using var archived = await archive;
        using var sent = await send;

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NotFound), (archived.StatusCode, sent.StatusCode));
        Assert.False(Directory.Exists(Path.Combine(state.Plans, id)));
    }

    [Fact]
    public async Task A_planner_being_told_is_never_told_twice_at_once() // R9
    {
        var notices = new PlannerNotices(terminals, app.Sessions);
        Waiting(AttentionKind.PermissionPrompt);
        await notices.RequestAsync(Planner, CancellationToken.None); // Pending.
        Waiting(AttentionKind.Finished);
        terminals.TypeHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var request = notices.RequestAsync(Planner, CancellationToken.None);
        var flush = notices.FlushAsync(CancellationToken.None);
        await Task.Delay(200);
        terminals.TypeHold.SetResult();
        await request;
        await flush;

        Assert.Equal([(Planner, Notice)], terminals.Lines);
        Assert.Equal(1, terminals.MostTypingAtOnce);
        Assert.Empty(notices.Pending);
    }

    [Fact]
    public async Task A_planner_whose_notice_fails_stays_pending_and_never_stops_the_others_being_told() // R9
    {
        terminals.Listed.Add(new OwnedTerminal(Other, AgentKind.ClaudeCode, "/p/other", DateTimeOffset.UnixEpoch, SessionId: OtherSession));
        var notices = new PlannerNotices(terminals, app.Sessions);
        Waiting(AttentionKind.PermissionPrompt);
        Waiting(AttentionKind.PermissionPrompt, OtherSession);
        await notices.RequestAsync(Planner, CancellationToken.None);
        await notices.RequestAsync(Other, CancellationToken.None);
        terminals.TypeFailure = terminal => terminal == Planner ? new TerminalHostException("send-keys failed") : null;
        Waiting(AttentionKind.Finished);
        Waiting(AttentionKind.Finished, OtherSession);

        await notices.FlushAsync(CancellationToken.None);

        Assert.Equal([(Other, Notice)], terminals.Lines);
        Assert.Equal([Planner], notices.Pending);
    }

    // Rules R13 and R14, added after the second review (rules-173-171.md).

    [Fact]
    public async Task Answers_are_sent_until_the_planner_has_read_them_whatever_the_revision_and_never_sent_twice() // R23
    {
        Directory.CreateDirectory(Path.Combine(Replies, "done"));
        File.WriteAllText(Path.Combine(Replies, "done", "Q-10-r6.json"), "{}"); // Read already.
        using var response = await SendAsync(7, Answer("Q-07", "x"), Reply("later", "Q-08", null));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["Q-07", "Q-08"], await SentAsync());

        var plan = state.ReadPlan(id);
        plan["revision"] = 8; // The planner saved its progress without reading them.
        state.WritePlan(id, plan);
        await Eventually(() => RevisionAsync().Result == 8);
        Assert.Equal(["Q-07", "Q-08"], await SentAsync());
        using var again = await SendAsync(8, Answer("Q-07", "y"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("Q-07 is already sent: the planner has not read it yet.", await ErrorOf(again));

        foreach (var file in Directory.EnumerateFiles(Replies))
        {
            File.Move(file, Path.Combine(Replies, "done", Path.GetFileName(file))); // The planner read them.
        }

        Assert.Empty(await SentAsync());
    }

    private async Task<int> RevisionAsync()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        var entry = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray().Single(p => (string)p!["plan"]!["id"]! == id)!;
        return (int)entry["plan"]!["revision"]!;
    }

    [Fact]
    public async Task After_typing_the_line_it_is_typed_again_only_after_the_planner_has_moved_on() // R14
    {
        var notices = new PlannerNotices(terminals, app.Sessions);
        Assert.Equal(NoticeState.Sent, await notices.RequestAsync(Planner, CancellationToken.None));

        // Its session still says "finished": that is older than the line just typed.
        Assert.Equal(NoticeState.Waiting, await notices.RequestAsync(Planner, CancellationToken.None));
        await notices.FlushAsync(CancellationToken.None);
        Assert.Single(terminals.Lines);

        await Task.Delay(20);
        Waiting(AttentionKind.Finished); // A newer update: its turn on the line has finished.
        await notices.FlushAsync(CancellationToken.None);
        Assert.Equal(2, terminals.Lines.Count);
        Assert.Empty(notices.Pending);
    }

    [Fact]
    public async Task A_reply_file_whose_revision_is_not_plain_digits_is_never_read_and_never_fails_the_list() // R15
    {
        Directory.CreateDirectory(Replies);
        File.WriteAllText(Path.Combine(Replies, "Q-08-r\u0667.json"), "{}"); // Arabic-Indic seven.
        File.WriteAllText(Path.Combine(Replies, "Q-09-r7.json"), "{}");

        Assert.Equal(["Q-09"], await SentAsync());
    }

    private async Task<List<string>> SentAsync()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/plans"), secret));
        var entry = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["plans"]!.AsArray().Single(p => (string)p!["plan"]!["id"]! == id)!;
        return entry["sent"]?.AsArray().Select(t => (string)t!).Order().ToList() ?? ["(no sent key)"];
    }


    [Fact]
    public async Task Only_the_record_chooses_where_replies_are_announced() // CP5, CP17
    {
        var folder = Path.Combine(state.Root, "planners");
        Directory.CreateDirectory(folder);
        const string other = "7a2d2c8f-3f5a-4d66-8e9b-4a2a2f1fab02";
        File.WriteAllText(Path.Combine(folder, id + ".json"), new JsonObject { ["schemaVersion"] = 1, ["terminal"] = other, ["source"] = "start", ["connectedAt"] = "2026-01-01T00:00:00.000Z" }.ToJsonString());
        terminals.Listed.Add(new OwnedTerminal(other, AgentKind.ClaudeCode, "/p/other", DateTimeOffset.UnixEpoch, SessionId: "recorded-session"));
        Waiting(AttentionKind.Finished, "recorded-session");
        using var response = await SendAsync(7, Answer("Q-07", "x"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([(other, Notice)], terminals.Lines);
    }

    private void Waiting(AttentionKind kind, string session = PlannerSession) =>
        app.Sessions.Receive(new SessionEvent(session, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(kind, null)));

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static JsonObject Answer(string target, string text) => Reply("answer", target, text);

    private static JsonObject Reply(string kind, string target, string? text) => new() { ["kind"] = kind, ["target"] = target, ["text"] = text };

    private Task<HttpResponseMessage> SendAsync(int revision, params JsonObject[] replies) =>
        PostAsync(id, new JsonObject { ["revision"] = revision, ["replies"] = new JsonArray([.. replies]) }.ToJsonString());

    private async Task<HttpResponseMessage> PostAsync(string plan, string body)
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{plan}/replies") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin); // As the Plan tab sends it.
        return await client.SendAsync(SwitchboardFactory.WithCookie(request, secret));
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();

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
}
