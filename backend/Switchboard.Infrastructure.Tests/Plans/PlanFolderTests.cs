using System.Text;
using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Infrastructure.Tests.Plans;

/// <summary>
/// #168: Switchboard reads <c>&lt;state&gt;/plans/&lt;id&gt;/plan.json</c> as untrusted (PSEC-05): only a valid id, no
/// symbolic link, within its size limit, valid JSON, matching plan-state.schema.json and the plan rules; its text
/// shown with secrets hidden (PSEC-04). The workflow comes from the plan's copy (ADR-0014).
/// </summary>
public sealed class PlanFolderTests : IDisposable
{
    private readonly PlanStateFolder state = new();

    public void Dispose() => state.Dispose();

    private PlanFolder Folder => new(state.Root);

    [Fact]
    public void PTC11_A_new_plan_reads_its_version_three_approval_instructions()
    {
        var id = state.AddFixture("good/plant-care-a1");
        var plan = state.ReadPlan(id);
        plan["workflow"]!["version"] = 3;
        state.WritePlan(id, plan);
        File.Copy(PlanStateFolder.Fixture("workflows/standard-3.json"), Path.Combine(state.Workflows, "standard-3.json"));

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));
        var workflow = Assert.IsType<PlanWorkflow>(good.Workflow);
        Assert.Equal(3, workflow.Version);
        Assert.Equal(new WorkflowApproval("A1", "S5",
            "Review the tech stack in the Plan tab and approve it or ask for changes"), workflow.Approvals[0]);
    }

    [Theory]
    [InlineData("good/plant-care-s3")]
    [InlineData("good/plant-care-a2")]
    [InlineData("good/switchboard-build")]
    [InlineData("hostile")]
    public void A_good_fixture_is_read_with_its_workflow(string fixture)
    {
        var id = state.AddFixture(fixture);

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.True(JsonNode.DeepEquals(state.ReadPlan(id), JsonNode.Parse(good.Plan.GetRawText())));
        var workflow = Assert.IsType<PlanWorkflow>(good.Workflow);
        Assert.Equal(("standard", 1), (workflow.Name, workflow.Version));
        Assert.Equal(["S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "S9", "S10", "S11", "S12"], workflow.Steps.Select(s => s.Id));
        Assert.Equal("Intake", workflow.Steps[0].Name);
        Assert.Equal("A2", workflow.Steps[5].Approval);
        Assert.Equal(new WorkflowApproval("A2", "S6", "Simon approves the PRD"), workflow.Approvals[1]);
        Assert.Equal(7, workflow.Approvals.Count);
        Assert.Contains("Q-21", workflow.QuestionIds);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_stack_review_carries_the_revision_it_was_read_at() // APB20
    {
        var id = state.AddFixture("good/plant-care-a1");

        var good = Assert.IsType<OutputRead.Good>(Folder.ReadOutput(id, "stack-review"));

        Assert.Equal(31, good.Revision);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_plan_that_moves_to_another_revision_while_its_review_is_read_is_refused() // APB20
    {
        var id = state.AddFixture("good/plant-care-a1");
        Assert.IsType<OutputRead.Good>(Folder.ReadOutput(id, "stack-review")); // Precondition: served when it stays still.
        var plan = state.ReadPlan(id);
        plan["revision"] = 32;

        var read = Folder.ReadOutput(id, "stack-review", afterFileRead: () => state.WritePlan(id, plan.ToJsonString()));

        Assert.IsType<OutputRead.Changed>(read);
    }

    [Theory]
    [InlineData("31.0")]
    [InlineData("1e20")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_revision_that_is_not_a_whole_64_bit_number_is_refused_never_thrown_out_of_the_review_read(string revision) // APB20
    {
        var id = state.AddFixture("good/plant-care-a1");
        var text = System.Text.RegularExpressions.Regex.Replace(state.ReadPlan(id).ToJsonString(), "\"revision\":[0-9]+", $"\"revision\":{revision}");
        Assert.Contains($"\"revision\":{revision}", text, StringComparison.Ordinal);
        state.WritePlan(id, text);

        var read = Folder.ReadOutput(id, "stack-review");

        Assert.IsNotType<OutputRead.Good>(read);
    }

    [Fact]
    public void The_hostile_plan_is_read_as_it_is_written_for_the_view_to_show_as_text()
    {
        var id = state.AddFixture("hostile");

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.Contains("<script>alert(1)</script>", good.Plan.GetProperty("idea").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_in_agent_written_text_are_hidden()
    {
        var id = state.AddFixture("good/plant-care-a2");
        var key = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 4));
        var plan = state.ReadPlan(id);
        plan["idea"] = $"Deploy with {key}";
        plan["history"]![0]!["text"] = $"password={key}";
        state.WritePlan(id, plan);

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.DoesNotContain(key, good.Plan.GetRawText(), StringComparison.Ordinal);
        Assert.Equal($"Deploy with {SecretMask.Hidden}", good.Plan.GetProperty("idea").GetString());
    }

    [Fact]
    public void A_secret_in_the_workflow_copy_is_hidden_too()
    {
        var id = state.AddFixture("good/plant-care-a2");
        var key = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 4));
        var workflow = JsonNode.Parse(File.ReadAllText(Path.Combine(state.Workflows, "standard-1.json")))!;
        workflow["steps"]![0]!["name"] = $"Intake {key}";
        File.WriteAllText(Path.Combine(state.Workflows, "standard-1.json"), workflow.ToJsonString());

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.Equal($"Intake {SecretMask.Hidden}", good.Workflow!.Steps[0].Name);
    }

    public static TheoryData<string, Action<PlanStateFolder>> UnreadableWorkflows => new()
    {
        { "missing", s => File.Delete(Path.Combine(s.Workflows, "standard-1.json")) },
        { "not JSON", s => File.WriteAllText(Path.Combine(s.Workflows, "standard-1.json"), "{ not json") },
        { "too large", s => File.WriteAllText(Path.Combine(s.Workflows, "standard-1.json"), Padded(File.ReadAllText(Path.Combine(s.Workflows, "standard-1.json")), 256 * 1024 + 1)) },
        { "another version inside", s => EditWorkflow(s, w => w["version"] = 2) },
        { "a step without a name", s => EditWorkflow(s, w => w["steps"]![0]!.AsObject().Remove("name")) },
        { "a step id that is not one", s => EditWorkflow(s, w => w["steps"]![0]!["id"] = "../S1") },
        { "steps not a list", s => EditWorkflow(s, w => w["steps"] = "S1") },
        { "an approval without its text", s => EditWorkflow(s, w => w["approvals"]![0]!["what"] = 7) },
        { "a question id that is not one", s => EditWorkflow(s, w => w["questions"]![0]!["id"] = "Q-1") },
        { "a symbolic link", s => Relink(Path.Combine(s.Workflows, "standard-1.json")) },
        { "a step name that is null", s => EditWorkflow(s, w => w["steps"]![0]!["name"] = null) },
        { "a question id that is null", s => EditWorkflow(s, w => w["questions"]![0]!["id"] = null) },
        { "a name that is null", s => EditWorkflow(s, w => w["name"] = null) },
    };

    [Theory]
    [MemberData(nameof(UnreadableWorkflows))]
    public void A_plan_whose_workflow_copy_cannot_be_read_is_read_without_its_workflow(string _, Action<PlanStateFolder> spoil)
    {
        var id = state.AddFixture("good/plant-care-s3");
        spoil(state);

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.Null(good.Workflow);
    }

    public static TheoryData<string, Func<PlanStateFolder, string, string>, string> RefusedPlans => new()
    {
        { "too large", (s, id) => Padded(File.ReadAllText(s.PlanFile(id)), 1024 * 1024 + 1), "too large" },
        { "not JSON", (_, _) => "{ \"schemaVersion\": 1, ", "not valid JSON" },
        { "empty", (_, _) => "", "not valid JSON" },
        { "a lone surrogate", (s, id) => Edit(s, id, p => p["idea"] = "SURROGATE").Replace("SURROGATE", "\\udc00", StringComparison.Ordinal), "not valid JSON" },
        { "nested too deep", (_, _) => new string('[', 200) + new string(']', 200), "not valid JSON" },
        { "an array", (_, _) => "[]", "refused by its schema" },
        { "an extra field", (_, _) => File.ReadAllText(PlanStateFolder.Fixture("bad/plan-extra-field.json")), "refused by its schema" },
        { "an output outside its folder", (_, _) => File.ReadAllText(PlanStateFolder.Fixture("bad/plan-output-outside-folder.json")), "refused by its schema" },
        { "an approval without outputs", (_, _) => File.ReadAllText(PlanStateFolder.Fixture("bad/plan-approval-without-outputs.json")), "refused by its schema" },
        { "an over-long idea", (s, id) => Edit(s, id, p => p["idea"] = new string('x', 4001)), "refused by its schema" },
        { "a date that is not one", (s, id) => Edit(s, id, p => p["updatedAt"] = "2026-02-30T10:00:00Z"), "refused by its schema" },
        { "a broken rule", (s, id) => Edit(s, id, p => p["questions"]!.AsArray().Add(p["questions"]![0]!.DeepClone())), "breaks the plan rules" },
        { "another plan's id", (s, id) => Edit(s, id, p => p["id"] = "another-plan"), "breaks the plan rules" },
    };

    [Theory]
    [MemberData(nameof(RefusedPlans))]
    public void A_plan_file_that_is_not_sound_is_refused_whole_for_its_reason(string _, Func<PlanStateFolder, string, string> content, string reason)
    {
        var id = state.AddFixture("good/plant-care-s3");
        var text = content(state, id);
        File.WriteAllBytes(state.PlanFile(id), Encoding.UTF8.GetBytes(text));

        var refused = Assert.IsType<PlanRead.Refused>(Folder.Read(id));

        Assert.Equal(reason, refused.Reason);
    }

    [Fact]
    public void A_plan_waiting_again_on_an_output_Simon_asked_to_change_is_refused_as_unsound() // RR8
    {
        var id = state.AddFixture("good/plant-care-a1");
        var text = Edit(state, id, p => p["history"]!.AsArray().Add(new JsonObject
        {
            ["at"] = "2026-12-17T12:00:00Z", ["kind"] = "changesRequested", ["target"] = "A1", ["text"] = "Use Postgres", ["by"] = "simon", ["source"] = "tab",
        }));
        File.WriteAllBytes(state.PlanFile(id), Encoding.UTF8.GetBytes(text));

        Assert.Equal("breaks the plan rules", Assert.IsType<PlanRead.Refused>(Folder.Read(id)).Reason);
    }

    [Fact]
    public void A_plan_waiting_again_after_a_new_recording_is_read_as_usual() // RR8
    {
        var id = state.AddFixture("good/plant-care-a1");
        var text = Edit(state, id, p =>
        {
            p["history"]!.AsArray().Add(new JsonObject
            {
                ["at"] = "2026-12-17T12:00:00Z", ["kind"] = "changesRequested", ["target"] = "A1", ["text"] = "Use Postgres", ["by"] = "simon", ["source"] = "tab",
            });
            p["history"]!.AsArray().Add(new JsonObject
            {
                ["at"] = "2026-12-17T12:30:00Z", ["kind"] = "outputRecorded", ["target"] = "S5", ["text"] = $"stack-review sha256 {new string('a', 64)}", ["by"] = "planner", ["source"] = "planner",
            });
        });
        File.WriteAllBytes(state.PlanFile(id), Encoding.UTF8.GetBytes(text));

        Assert.IsType<PlanRead.Good>(Folder.Read(id));
    }

    [Fact]
    public void A_file_that_is_not_utf_8_is_refused()
    {
        var id = state.AddFixture("good/plant-care-s3");
        File.WriteAllBytes(state.PlanFile(id), [0x22, 0xff, 0xfe, 0x22]);

        Assert.Equal("not valid JSON", Assert.IsType<PlanRead.Refused>(Folder.Read(id)).Reason);
    }

    [Fact]
    public void A_plan_file_that_is_a_symbolic_link_is_refused_and_not_followed()
    {
        var id = state.AddFixture("good/plant-care-s3");
        Relink(state.PlanFile(id));

        Assert.Equal("not a plain file", Assert.IsType<PlanRead.Refused>(Folder.Read(id)).Reason);
    }

    [Fact]
    public void A_plan_folder_without_a_plan_file_is_missing()
    {
        Directory.CreateDirectory(Path.Combine(state.Plans, "empty-plan"));

        Assert.IsType<PlanRead.Missing>(Folder.Read("empty-plan"));
        Assert.IsType<PlanRead.Missing>(Folder.Read("no-such-plan"));
    }

    [Fact]
    public void A_plan_file_that_is_a_folder_is_refused()
    {
        Directory.CreateDirectory(state.PlanFile("odd-plan"));

        Assert.Equal("not a plain file", Assert.IsType<PlanRead.Refused>(Folder.Read("odd-plan")).Reason);
    }

    [Theory]
    [InlineData("_workflows")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("../plans/plant-care")]
    [InlineData("Plant-care")]
    [InlineData("")]
    public void An_id_that_is_not_a_plan_id_is_never_read(string id)
    {
        state.AddFixture("good/plant-care-s3");
        File.Copy(state.PlanFile("plant-care"), Path.Combine(state.Plans, "plan.json"));
        File.Copy(state.PlanFile("plant-care"), Path.Combine(state.Workflows, "plan.json"));

        Assert.IsType<PlanRead.Missing>(Folder.Read(id));
    }

    [Fact]
    public void Only_real_folders_named_as_plan_ids_are_plans()
    {
        state.AddFixture("good/plant-care-s3");
        state.AddFixture("good/switchboard-build");
        Directory.CreateDirectory(Path.Combine(state.Plans, "Upper-Case"));
        Directory.CreateDirectory(Path.Combine(state.Plans, ".hidden"));
        File.WriteAllText(Path.Combine(state.Plans, "a-file"), "{}");
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(state.Plans, "linked-plan"), elsewhere);

        Assert.Equal(["plant-care", "switchboard-plan"], Folder.PlanIds());
    }

    [Fact]
    public void A_plan_folder_that_is_a_symbolic_link_is_not_read()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var moved = Path.Combine(state.Root, "moved");
        Directory.Move(Path.Combine(state.Plans, id), moved);
        Directory.CreateSymbolicLink(Path.Combine(state.Plans, id), moved);

        Assert.Equal("not a plain file", Assert.IsType<PlanRead.Refused>(Folder.Read(id)).Reason);
    }

    [Fact]
    public void A_plans_folder_that_is_a_symbolic_link_holds_no_plans()
    {
        state.AddFixture("good/plant-care-s3");
        var moved = Path.Combine(state.Root, "moved-plans");
        Directory.Move(state.Plans, moved);
        Directory.CreateSymbolicLink(state.Plans, moved);

        Assert.Empty(Folder.PlanIds());
        Assert.IsType<PlanRead.Missing>(Folder.Read("plant-care"));
    }

    [Fact]
    public void Without_a_plans_folder_there_are_no_plans()
    {
        Directory.Delete(state.Plans);

        Assert.Empty(Folder.PlanIds());
    }

    internal static string Padded(string json, int size)
    {
        var node = JsonNode.Parse(json)!.ToJsonString();
        return node + new string(' ', Math.Max(0, size - Encoding.UTF8.GetByteCount(node)));
    }

    [Theory]
    [InlineData("a name with a lone surrogate", "\"\\ud800\":1,")]
    public void A_hostile_plan_file_is_refused_never_thrown_out_of_the_reader(string _, string inserted)
    {
        var id = state.AddFixture("good/plant-care-s3");
        var text = state.ReadPlan(id).ToJsonString();
        state.WritePlan(id, "{" + inserted + text[1..]);

        Assert.IsType<PlanRead.Refused>(Folder.Read(id));
    }

    [Fact]
    public void A_number_too_large_for_a_double_is_refused_never_thrown_out_of_the_reader()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var text = System.Text.RegularExpressions.Regex.Replace(state.ReadPlan(id).ToJsonString(), "\"revision\":[0-9]+", "\"revision\":1e400");
        Assert.Contains("1e400", text, StringComparison.Ordinal);
        state.WritePlan(id, text);

        Assert.IsType<PlanRead.Refused>(Folder.Read(id));
    }

    [Fact]
    public void A_workflow_version_written_as_1_point_0_is_read_as_version_1_with_its_rules()
    {
        var id = state.AddFixture("good/plant-care-a2");
        state.WritePlan(id, state.ReadPlan(id).ToJsonString().Replace("\"version\":1}", "\"version\":1.0}", StringComparison.Ordinal));

        var good = Assert.IsType<PlanRead.Good>(Folder.Read(id));

        Assert.NotNull(good.Workflow);
    }

    [Fact]
    public void A_workflow_copy_whose_version_is_written_as_1_point_0_is_still_that_copy()
    {
        var id = state.AddFixture("good/plant-care-a2");
        var path = Path.Combine(state.Workflows, "standard-1.json");
        File.WriteAllText(path, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path), "\"version\":\\s*1\\b", "\"version\":1.0", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
        Assert.Contains("1.0", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.NotNull(Assert.IsType<PlanRead.Good>(Folder.Read(id)).Workflow);
    }

    [Fact]
    public void A_workflow_version_too_large_to_be_one_is_refused_not_read_without_its_rules()
    {
        var id = state.AddFixture("good/plant-care-a2");
        state.WritePlan(id, Edit(state, id, plan => plan["workflow"]!["version"] = 3_000_000_000L));

        Assert.IsType<PlanRead.Refused>(Folder.Read(id));
    }

    [Fact]
    public void A_plan_whose_identifier_looks_like_a_secret_is_refused()
    {
        var id = state.AddFixture("good/plant-care-a2");
        var key = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 4));
        state.WritePlan(id, Edit(state, id, plan => plan["planner"]!["terminal"] = key));

        Assert.IsType<PlanRead.Refused>(Folder.Read(id));
    }

    [Fact]
    public void A_workflows_folder_that_is_a_symbolic_link_is_not_looked_into_by_the_stamp()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var elsewhere = Path.Combine(state.Root, "elsewhere");
        Directory.Move(state.Workflows, elsewhere);
        Directory.CreateSymbolicLink(state.Workflows, elsewhere);
        var before = Folder.Stamp(id);

        File.WriteAllText(Path.Combine(elsewhere, "more.json"), "{}");

        Assert.Equal(before, Folder.Stamp(id));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_workflows_folder_it_may_not_list_leaves_the_plans_stampable_and_readable_without_their_workflow()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var before = Folder.Stamp(id);
        File.SetUnixFileMode(state.Workflows, UnixFileMode.None);
        try
        {
            var locked = Folder.Stamp(id);
            Assert.NotEqual(before, locked);
            Assert.Null(Assert.IsType<PlanRead.Good>(Folder.Read(id)).Workflow);
        }
        finally
        {
            File.SetUnixFileMode(state.Workflows, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal(before, Folder.Stamp(id));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_workflows_folder_that_can_be_searched_but_not_listed_gives_no_workflow_as_its_stamp_says()
    {
        var id = state.AddFixture("good/plant-care-s3");
        File.SetUnixFileMode(state.Workflows, UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        try
        {
            Assert.Null(Assert.IsType<PlanRead.Good>(Folder.Read(id)).Workflow);
        }
        finally
        {
            File.SetUnixFileMode(state.Workflows, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.NotNull(Assert.IsType<PlanRead.Good>(Folder.Read(id)).Workflow);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_plan_folder_it_may_not_list_is_refused_never_taken_for_a_plan_that_is_gone()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var folder = Path.Combine(state.Plans, id);
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            Assert.IsType<PlanRead.Refused>(Folder.Read(id));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_state_folder_it_may_not_search_is_no_answer_never_an_empty_list_of_plans()
    {
        var id = state.AddFixture("good/plant-care-s3");
        File.SetUnixFileMode(state.Root, UnixFileMode.UserRead);
        try
        {
            // Every way in gives no answer or a refusal, never "no plan here" (each was a separate bug).
            Assert.ThrowsAny<UnauthorizedAccessException>(() => Folder.PlanIds());
            Assert.ThrowsAny<UnauthorizedAccessException>(() => Folder.Stamp(id));
            Assert.Equal(new PlanRead.Refused("could not be read"), Folder.Read(id));
        }
        finally
        {
            File.SetUnixFileMode(state.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // One rule at every level the reader looks through: a folder it may list but not search hides whether what is inside
    // is there, so the plan is refused and its stamp gives no answer; never "no plan here".
    [Theory]
    [InlineData("")]
    [InlineData("plans")]
    [InlineData("plans/{id}")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_folder_it_may_not_search_at_any_level_refuses_the_plan_never_takes_it_for_gone(string level)
    {
        var id = state.AddFixture("good/plant-care-s3");
        var folder = Path.Combine(state.Root, level.Replace("{id}", id, StringComparison.Ordinal));
        File.SetUnixFileMode(folder, UnixFileMode.UserRead);
        try
        {
            Assert.Equal(new PlanRead.Refused("could not be read"), Folder.Read(id));
            Assert.ThrowsAny<Exception>(() => Folder.Stamp(id));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static string Edit(PlanStateFolder state, string id, Action<JsonObject> change)
    {
        var plan = state.ReadPlan(id);
        change(plan);
        return plan.ToJsonString();
    }

    private static void EditWorkflow(PlanStateFolder state, Action<JsonNode> change)
    {
        var path = Path.Combine(state.Workflows, "standard-1.json");
        var workflow = JsonNode.Parse(File.ReadAllText(path))!;
        change(workflow);
        File.WriteAllText(path, workflow.ToJsonString());
    }

    /// <summary>Moves the file aside and leaves a symbolic link to it in its place.</summary>
    private static void Relink(string path)
    {
        var target = path + ".real";
        File.Move(path, target);
        File.CreateSymbolicLink(path, target);
    }
}
