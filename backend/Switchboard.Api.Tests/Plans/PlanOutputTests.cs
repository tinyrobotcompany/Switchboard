using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// <c>GET /api/plans/{id}/outputs/{output}</c> serves a plan's stack review to the Plan tab, checked first by its schema
/// and rules (docs/contracts/stack-review.md). Rules APB1 to APB6, APB14, APB16 and APB17 in
/// docs/rules/APB-plan-approvals-backend.md, agreed with Simon before these tests.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanOutputTests : IDisposable
{
    private const string CouldNotRead = "This stack review could not be read.";
    private readonly PlanStateFolder state = new();
    private readonly SwitchboardFactory factory;
    private readonly string id;

    public PlanOutputTests()
    {
        factory = new SwitchboardFactory(state.Root);
        id = state.AddFixture("good/plant-care-a1"); // Waiting for A1, with its stack review.
    }

    private string ReviewFile => Path.Combine(state.Plans, id, "stack-review.json");

    public void Dispose()
    {
        factory.Dispose();
        state.Dispose();
    }

    [Fact]
    public async Task The_stack_review_is_served_with_its_output_rows_and_the_revision_it_was_read_at() // APB1, APB20
    {
        await AssertServedAsync(id);
        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(["output", "revision", "review"], body.Select(p => p.Key));
        Assert.Equal(31, (int)body["revision"]!); // plant-care-a1 is at revision 31.
        var output = body["output"]!.AsObject();
        Assert.Equal(["id", "title", "kind", "parts"], output.Select(p => p.Key));
        Assert.Equal(("stack-review", "stackReview"), ((string)output["id"]!, (string)output["kind"]!));
        Assert.Equal(9, output["parts"]!.AsArray().Count);
        Assert.Equal(9, body["review"]!["layers"]!.AsArray().Count);
        Assert.Equal("Azure Table Storage", (string)body["review"]!["layers"]![3]!["choice"]!);
    }

    public static TheoryData<string, string, string> NotThere() => new()
    {
        { "an unknown plan", "/api/plans/no-such-plan/outputs/stack-review", "This plan is no longer there. Reload the page." },
        { "an impossible plan id", "/api/plans/Plant-Care/outputs/stack-review", "This plan is no longer there. Reload the page." },
        { "an unknown output", "/api/plans/plant-care/outputs/prd", "This output is no longer there. Reload the page." },
        { "an output id in another letter case (APB17)", "/api/plans/plant-care/outputs/Stack-Review", "This output is no longer there. Reload the page." },
        { "an output id that is a path", "/api/plans/plant-care/outputs/..%2Fplan.json", "This output is no longer there. Reload the page." },
        { "an output id with an underscore", "/api/plans/plant-care/outputs/stack_review", "This output is no longer there. Reload the page." },
    };

    [Theory]
    [MemberData(nameof(NotThere))]
    public async Task A_plan_or_output_that_is_not_there_is_not_found_with_a_sentence(string because, string path, string error) // APB1, APB15, APB17
    {
        using var response = await GetAsync(path);

        Assert.True(response.StatusCode == HttpStatusCode.NotFound, because);
        Assert.Equal(error, await ErrorOf(response));
    }

    [Fact]
    public async Task An_output_of_another_kind_is_not_served_here() // APB1
    {
        var other = state.AddFixture("good/plant-care-a2", "plant-care-prd"); // Its output is the PRD, a document.
        var plan = state.ReadPlan(other);
        plan["outputs"]![0]!["kind"] = "files";
        plan["id"] = other; // A plan's id is its folder's name.
        state.WritePlan(other, plan);
        await AssertServedAsync(other);

        using var response = await GetAsync($"/api/plans/{other}/outputs/prd");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This output type cannot be shown here.", await ErrorOf(response));
    }

    [Theory]
    [InlineData("recorded")]
    [InlineData("changed")]
    [InlineData("invalid UTF8")]
    [InlineData("blank")]
    [InlineData("unrecorded")]
    public async Task Only_the_recorded_PRD_is_served_and_masked(string variant) // PRD2
    {
        var other = state.AddFixture("good/plant-care-a2", "plant-care-prd");
        var plan = state.ReadPlan(other);
        plan["id"] = other;
        var file = Path.Combine(state.Plans, other, "prd.md");
        byte[] content = variant switch
        {
            "invalid UTF8" => [0xff],
            "blank" => " "u8.ToArray(),
            _ => "# Plants\npassword=never-show-me123456789"u8.ToArray(),
        };
        File.WriteAllBytes(file, content);
        if (variant != "unrecorded")
        {
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
            plan["history"]!.AsArray().Add(new JsonObject
            {
                ["kind"] = "outputRecorded",
                ["target"] = "S6",
                ["text"] = $"prd sha256 {hash}",
                ["by"] = "planner",
                ["source"] = "planner",
                ["at"] = plan["updatedAt"]!.DeepClone(),
            });
        }

        state.WritePlan(other, plan);
        if (variant == "changed")
        {
            File.AppendAllText(file, "changed");
        }

        using var response = await GetAsync($"/api/plans/{other}/outputs/prd");
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("never-show-me123456789", text);
        if (variant == "recorded")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = JsonNode.Parse(text)!;
            Assert.StartsWith("# Plants", (string?)body["review"]);
            Assert.Equal("document", (string?)body["output"]!["kind"]);
            Assert.Equal((long)plan["revision"]!, (long)body["revision"]!);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
    }

    public static TheoryData<string> Unreadable() => ["a link", "a folder", "a named pipe", "over 1 MiB"];

    [Theory]
    [MemberData(nameof(Unreadable))]
    public async Task A_review_file_that_is_not_a_plain_file_within_1_MiB_is_refused_without_its_reason(string what) // APB2, APB16
    {
        var elsewhere = Path.Combine(state.Root, "elsewhere.json");
        File.Copy(ReviewFile, elsewhere);
        File.Delete(ReviewFile);
        switch (what)
        {
            case "a link":
                File.CreateSymbolicLink(ReviewFile, elsewhere); // Same content, but never read through a link.
                break;
            case "a folder":
                Directory.CreateDirectory(ReviewFile);
                break;
            case "a named pipe": // Opening it for reading would wait for a writer for ever.
                using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mkfifo", [ReviewFile]) { UseShellExecute = false })!)
                {
                    await make.WaitForExitAsync();
                    Assert.Equal(0, make.ExitCode);
                }

                break;
            case "over 1 MiB":
                var review = JsonNode.Parse(File.ReadAllText(elsewhere))!;
                review["layers"]![0]!["reason"] = "x";
                var text = review.ToJsonString();
                File.WriteAllText(ReviewFile, text + new string(' ', (1024 * 1024) + 1 - text.Length)); // Valid JSON, one byte too many.
                break;
        }

        await AssertServedAsync(id); // The plan itself is still sound: only its review cannot be read.
        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(CouldNotRead, await ErrorOf(response));
    }

    [Fact]
    public async Task A_missing_review_answers_as_a_refused_plan_does() // APB2 (Simon, 2026-12-17)
    {
        await AssertServedAsync(id); // As in use: the plan is shown first, and its review goes missing later.
        using (var first = await GetAsync($"/api/plans/{id}/outputs/stack-review"))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        File.Delete(ReviewFile);

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This plan is no longer there. Reload the page.", await ErrorOf(response));
    }

    [Fact]
    public async Task A_review_of_exactly_1_MiB_is_read() // APB16
    {
        await AssertServedAsync(id);
        var text = File.ReadAllText(ReviewFile).TrimEnd();
        File.WriteAllText(ReviewFile, text + new string(' ', (1024 * 1024) - text.Length));

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_review_the_rules_refuse_is_never_shown_in_part() // APB3
    {
        await AssertServedAsync(id);
        var review = JsonNode.Parse(File.ReadAllText(ReviewFile))!;
        review["layers"]![0]!["choice"] = "Swift only";
        File.WriteAllText(ReviewFile, review.ToJsonString());

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("language-runtime: keep is the standard as it stands, so it names no choice", await ErrorOf(response));
    }

    [Fact]
    public async Task A_review_the_schema_refuses_is_refused_before_the_rules_run() // APB3
    {
        await AssertServedAsync(id);
        var review = JsonNode.Parse(File.ReadAllText(ReviewFile))!.AsObject();
        review.Remove("facts");
        review["layers"] = new JsonArray(); // The rules would crash on this shape; the schema refuses it first.
        File.WriteAllText(ReviewFile, review.ToJsonString());

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.StartsWith("/", await ErrorOf(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_hostile_review_is_served_as_data() // APB3
    {
        await AssertServedAsync(id);
        File.Copy(PlanStateFolder.Fixture("stack-review/hostile.json"), ReviewFile, overwrite: true);

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<script>", (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["review"]!["layers"]![0]!["reason"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secrets_in_a_review_are_hidden_but_its_fixed_values_are_not() // APB4
    {
        await AssertServedAsync(id);
        var key = "sk" + "-proj-" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 5));
        var review = JsonNode.Parse(File.ReadAllText(ReviewFile))!;
        review["layers"]![0]!["reason"] = $"Call it with {key}";
        review["facts"]![0]!["fact"] = $"Token {key}";
        review["standardChanges"] = new JsonArray(new JsonObject { ["layer"] = "backend", ["proposal"] = $"Use {key}" }); // Free text named like a fixed value.
        File.WriteAllText(ReviewFile, review.ToJsonString());

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains("Call it with [hidden]", body, StringComparison.Ordinal);
        Assert.Equal("Use [hidden]", (string)JsonNode.Parse(body)!["review"]!["standardChanges"]![0]!["proposal"]!);
        var served = JsonNode.Parse(body)!["review"]!;
        Assert.Equal(("language-runtime", "keep", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"),
            ((string)served["layers"]![0]!["id"]!, (string)served["layers"]![0]!["proposal"]!, (string)served["standard"]!["sha256"]!));
    }

    [Fact]
    public async Task A_refusal_never_shows_a_secret_from_the_file() // APB4: refusal messages quote names from the file
    {
        await AssertServedAsync(id);
        var key = "sk" + "-proj-" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 5));
        var review = JsonNode.Parse(File.ReadAllText(ReviewFile))!.AsObject();
        review[key] = 1; // The schema refuses a property it does not know, by name.
        File.WriteAllText(ReviewFile, review.ToJsonString());

        using var response = await GetAsync($"/api/plans/{id}/outputs/stack-review");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains("[hidden]", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_session_cookie_nothing_is_served() // APB6
    {
        using var client = factory.CreateLocalClient();
        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/plans/{id}/outputs/stack-review"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("Azure Table Storage", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Reading_a_review_writes_nothing() // APB14, APB18
    {
        await AssertServedAsync(id);
        var folder = Path.Combine(state.Plans, id);
        string Snapshot() => string.Join('\n', Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(entry => $"{entry} {File.GetLastWriteTimeUtc(entry):O}"));
        var before = Snapshot();

        using (var good = await GetAsync($"/api/plans/{id}/outputs/stack-review"))
        {
            Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        }

        Assert.Equal(before, Snapshot()); // A good read writes nothing.

        File.Delete(ReviewFile);
        Directory.CreateDirectory(ReviewFile); // A review that cannot be read, in a plan that is still sound.
        var unreadable = Snapshot();
        using (var refused = await GetAsync($"/api/plans/{id}/outputs/stack-review"))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        Assert.Equal(unreadable, Snapshot()); // A refused read writes nothing either.
    }

    /// <summary>Precondition: the plan itself is read and served, so a test's answer comes from the output endpoint.</summary>
    private async Task AssertServedAsync(string plan)
    {
        using var response = await GetAsync($"/api/plans/{plan}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"precondition: plan {plan} is served, not {response.StatusCode}");
    }

    private async Task<HttpResponseMessage> GetAsync(string path)
    {
        using var client = factory.CreateLocalClient();
        client.Timeout = TimeSpan.FromSeconds(10); // A read that hangs fails here, never stalls the suite.
        var secret = await factory.SignInAsync(client);
        return await client.SendAsync(SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, path), secret));
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();

    [Theory]
    [InlineData("recorded")]
    [InlineData("changed")]
    [InlineData("malformed")]
    [InlineData("missing record")]
    [InlineData("bad index")]
    [InlineData("bad entry")]
    [InlineData("missing file")]
    [InlineData("bad title")]
    [InlineData("bad markdown")]
    [InlineData("zero PR")]
    [InlineData("leading zero")]
    [InlineData("valid PR")]
    public async Task Only_recorded_decisions_are_served(string variant) // ADR2
    {
        var other = state.AddFixture("good/plant-care-a2", "plant-care-adr");
        var plan = state.ReadPlan(other);
        plan["id"] = other;
        plan["steps"]![5]!["status"] = "done";
        plan["steps"]![6]!["status"] = "waitingForSimon";
        plan["waitingFor"] = JsonNode.Parse("""{"kind":"approval","step":"S7","approval":"A3","outputs":["adrs"]}""");
        plan["outputs"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"adrs","kind":"files","title":"Decisions","file":"adrs.json","step":"S7","pullRequest":null,"parts":[{"id":"ADR-0001","label":"Storage"}]}
            """));
        var file = Path.Combine(state.Plans, other, "adrs.json");
        var content = variant == "malformed" ? "{}" : """
            {"index":"[Storage](0001-storage.md)","decisions":[{"file":"0001-storage.md","title":"Storage","layer":"data-storage","markdown":"# Storage\npassword=never-show-me123456789"}]}
            """;
        if (variant is "zero PR" or "leading zero" or "valid PR")
        {
            plan["repository"]!["isNew"] = false;
            plan["repository"]!["path"] = "/plants";
            var number = variant == "zero PR" ? "0" : variant == "leading zero" ? "02" : "42";
            plan["outputs"]![1]!["pullRequest"] = "https://github.com/example/plant-care/pull/" + number;
        }

        content = variant switch
        {
            "bad index" => """{"index":1,"decisions":[{}]}""",
            "bad entry" => """{"index":"x","decisions":[false]}""",
            "missing file" => """{"index":"x","decisions":[{}]}""",
            "bad title" => """{"index":"[Storage](0001-storage.md)","decisions":[{"file":"0001-storage.md","title":1}]}""",
            "bad markdown" => """{"index":"[Storage](0001-storage.md)","decisions":[{"file":"0001-storage.md","title":"Storage","markdown":{}}]}""",
            _ => content,
        };
        File.WriteAllText(file, content);
        if (variant != "missing record")
        {
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
            plan["history"]!.AsArray().Add(new JsonObject
            {
                ["kind"] = "outputRecorded", ["target"] = "S7", ["text"] = $"adrs sha256 {hash}",
                ["by"] = "planner", ["source"] = "planner", ["at"] = plan["updatedAt"]!.DeepClone(),
            });
        }

        state.WritePlan(other, plan);
        await AssertServedAsync(other);
        if (variant == "changed")
        {
            File.AppendAllText(file, " ");
        }

        using var response = await GetAsync($"/api/plans/{other}/outputs/adrs");
        Assert.Equal(variant is "recorded" or "valid PR" ? HttpStatusCode.OK : HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stack review", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("never-show", body, StringComparison.Ordinal);
        if (variant == "recorded")
        {
            Assert.Contains("[hidden]", body, StringComparison.Ordinal);
            Assert.Contains("0001-storage.md", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("recorded")]
    [InlineData("changed")]
    [InlineData("wrong kind")]
    [InlineData("unrecorded")]
    public async Task Only_the_recorded_backlog_is_served(string variant) // BKL1 BKL2 BKL3
    {
        var other = state.AddFixture("good/plant-care-a2", "plant-care-backlog");
        var plan = state.ReadPlan(other);
        plan["id"] = other;
        for (var index = 5; index < 8; index++)
        {
            plan["steps"]![index]!["status"] = "done";
        }

        plan["steps"]![8]!["status"] = "waitingForSimon";
        plan["waitingFor"] = JsonNode.Parse("""{"kind":"approval","step":"S9","approval":"A5","outputs":["backlog"]}""");
        var draft = JsonNode.Parse("""
            {"id":"backlog","kind":"backlog","title":"Backlog","file":"backlog.md","step":"S9","pullRequest":null,"parts":[{"id":"PLT-002","label":"Plant"}]}
            """)!;
        if (variant == "wrong kind")
        {
            draft["kind"] = "document";
        }

        plan["outputs"]!.AsArray().Add(draft);
        var file = Path.Combine(state.Plans, other, "backlog.md");
        File.WriteAllText(file, "## PLT-002 Plant\npassword=never-show-me123456789");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        if (variant != "unrecorded")
        {
            plan["history"]!.AsArray().Add(new JsonObject
            {
                ["kind"] = "outputRecorded", ["target"] = "S9", ["text"] = $"backlog sha256 {hash}",
                ["by"] = "planner", ["source"] = "planner", ["at"] = plan["updatedAt"]!.DeepClone(),
            });
        }

        state.WritePlan(other, plan);
        if (variant == "changed")
        {
            File.AppendAllText(file, "changed");
        }

        using var response = await GetAsync($"/api/plans/{other}/outputs/backlog");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("never-show-me123456789", body);
        if (variant == "recorded")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("PLT-002 Plant", body);
        }
        else
        {
            Assert.False(response.IsSuccessStatusCode);
        }
    }
}
