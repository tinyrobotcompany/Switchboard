using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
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
        { "an approval", """{"revision":7,"replies":[{"kind":"approve","target":"A1","text":null}]}""", HttpStatusCode.BadRequest, "Approve it in the planner's terminal." },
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
        Assert.Equal("Q-08 is already answered", await ErrorOf(response));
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

    private void Waiting(AttentionKind kind) =>
        app.Sessions.Receive(new SessionEvent(PlannerSession, null, DateTimeOffset.UtcNow, "{}", new AttentionRaised(kind, null)));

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
