using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Tests.Codex;

/// <summary>
/// Simon, 2026-12-09: a Codex session waiting for his decision still showed as working. Codex logs no approval prompt,
/// but a command it asks to run outside its sandbox (<c>sandbox_permissions: "require_escalated"</c>) waits for him,
/// unless a rule he already approved (<c>~/.codex/rules/*.rules</c>, <c>decision="allow"</c>) covers it.
/// </summary>
public sealed class CodexApprovalTests : IDisposable
{
    private readonly string rules = Directory.CreateTempSubdirectory("switchboard-codex-rules-").FullName;

    public void Dispose() => Directory.Delete(rules, recursive: true);

    private CodexRolloutReader Reader() => new("s", null, new CodexApprovals(rules));

    private void Allow(params string[] pattern) => File.AppendAllText(Path.Combine(rules, "default.rules"),
        $"prefix_rule(pattern={JsonSerializer.Serialize(pattern)}, decision=\"allow\")\n");

    private static string Exec(string call) => JsonSerializer.Serialize(new
    {
        timestamp = "2026-12-09T19:00:00Z",
        type = "response_item",
        payload = new { type = "custom_tool_call", call_id = "c1", name = "exec", input = $"text(await tools.exec_command({call}));" },
    });

    private static string Function(object arguments) => JsonSerializer.Serialize(new
    {
        timestamp = "2026-12-09T19:00:00Z",
        type = "response_item",
        payload = new { type = "function_call", call_id = "c2", name = "exec_command", arguments = JsonSerializer.Serialize(arguments) },
    });

    private static string Output(string callId) => JsonSerializer.Serialize(new
    {
        timestamp = "2026-12-09T19:00:30Z",
        type = "response_item",
        payload = new { type = "custom_tool_call_output", call_id = callId, output = "done" },
    });

    private static List<EventPayload> Read(CodexRolloutReader reader, params string[] lines) =>
        lines.SelectMany(reader.Read).Select(e => e.Payload).ToList();

    [Fact]
    public void A_command_outside_the_sandbox_asks_Simon_with_its_justification()
    {
        var payloads = Read(Reader(), Exec("""{cmd:"git push origin main",sandbox_permissions:"require_escalated",justification:"May I push the fix to GitHub?"}"""));

        Assert.IsType<ToolCallStarted>(payloads[0]);
        Assert.Equal(new AttentionRaised(AttentionKind.PermissionPrompt, "May I push the fix to GitHub?"), payloads[^1]);
    }

    [Fact]
    public void A_function_call_outside_the_sandbox_asks_Simon_too()
    {
        var payloads = Read(Reader(), Function(new { cmd = "npm install", sandbox_permissions = "require_escalated", justification = "Install the packages?" }));

        Assert.Equal(new AttentionRaised(AttentionKind.PermissionPrompt, "Install the packages?"), payloads[^1]);
    }

    [Fact]
    public void Without_a_justification_the_command_itself_is_what_Simon_is_asked_about()
    {
        var payloads = Read(Reader(), Exec("""{cmd:"rm -rf build",sandbox_permissions:"require_escalated"}"""));

        Assert.Equal(new AttentionRaised(AttentionKind.PermissionPrompt, "Run outside the sandbox: rm -rf build"), payloads[^1]);
    }

    [Fact]
    public void A_command_covered_by_a_rule_Simon_approved_runs_without_asking()
    {
        Allow("git", "ls-remote");

        var payloads = Read(Reader(), Exec("""{cmd:"git ls-remote origin refs/heads/main",sandbox_permissions:"require_escalated",justification:"Check GitHub?"}"""));

        Assert.DoesNotContain(payloads, p => p is AttentionRaised);
    }

    [Fact]
    public void A_rule_covers_only_commands_that_start_with_its_whole_pattern()
    {
        Allow("git", "ls-remote");

        var payloads = Read(Reader(), Exec("""{cmd:"git push origin main",sandbox_permissions:"require_escalated",justification:"Push?"}"""));

        Assert.Contains(new AttentionRaised(AttentionKind.PermissionPrompt, "Push?"), payloads);
    }

    [Fact]
    public void Chained_commands_run_without_asking_only_when_every_one_is_approved()
    {
        Allow("git", "fetch");
        Allow("git", "status");

        Assert.DoesNotContain(Read(Reader(), Exec("""{cmd:"git fetch origin && git status --short",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
        Assert.Contains(Read(Reader(), Exec("""{cmd:"git fetch origin && git push",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void A_rule_that_forbids_or_prompts_approves_nothing()
    {
        File.WriteAllText(Path.Combine(rules, "default.rules"), "prefix_rule(pattern=[\"git\", \"push\"], decision=\"prompt\")\n");

        Assert.Contains(Read(Reader(), Exec("""{cmd:"git push",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void Its_result_ends_the_wait()
    {
        var reader = Reader();

        var payloads = Read(reader, Exec("""{cmd:"git push",sandbox_permissions:"require_escalated",justification:"Push?"}"""), Output("c1"));

        Assert.IsType<ToolCallFinished>(payloads[^1]); // The session clears its attention when a tool call finishes.
    }

    [Fact]
    public void A_command_inside_the_sandbox_never_asks()
    {
        Assert.DoesNotContain(Read(Reader(), Exec("""{cmd:"git status"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void Without_a_rules_folder_every_command_outside_the_sandbox_asks()
    {
        var reader = new CodexRolloutReader("s", null, new CodexApprovals(Path.Combine(rules, "missing")));

        Assert.Contains(Read(reader, Exec("""{cmd:"git push",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    // Codex review of #127: rules in any order, over several lines, with other arguments or comments, still count.
    [Theory]
    [InlineData("prefix_rule(decision=\"allow\", pattern=[\"git\", \"ls-remote\"])")]
    [InlineData("prefix_rule(\n    pattern = [\"git\", \"ls-remote\"],\n    decision = \"allow\",\n)")]
    [InlineData("# Approved on Tuesday (for the release check)\nprefix_rule(pattern=[\"git\", \"ls-remote\"], justification=\"Check (remote) state\", decision=\"allow\")")]
    [InlineData("prefix_rule(pattern=[\"git\", [\"ls-remote\", \"fetch\"]], decision=\"allow\")")]
    public void A_rule_written_any_way_Codex_accepts_still_approves(string rule)
    {
        File.WriteAllText(Path.Combine(rules, "default.rules"), rule + "\n");

        Assert.DoesNotContain(Read(Reader(), Exec("""{cmd:"git ls-remote origin",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void An_alternative_in_a_rule_covers_only_its_listed_words()
    {
        File.WriteAllText(Path.Combine(rules, "default.rules"), "prefix_rule(pattern=[\"git\", [\"ls-remote\", \"fetch\"]], decision=\"allow\")\n");

        Assert.Contains(Read(Reader(), Exec("""{cmd:"git push",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    // Codex review of #127: a single & starts another command, which must be approved too.
    [Fact]
    public void A_command_sent_to_the_background_after_an_approved_one_still_asks()
    {
        Allow("git", "status");

        Assert.Contains(Read(Reader(), Exec("""{cmd:"git status & git push",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void The_reader_can_still_be_built_without_approvals()
    {
        var constructor = typeof(CodexRolloutReader).GetConstructor([typeof(string), typeof(Switchboard.Infrastructure.Git.GitLocator)]);

        Assert.NotNull(constructor);
    }

    // Codex review of #127: separators inside quotes belong to the argument, as in the shell.
    [Theory]
    [InlineData("curl 'https://example.test/?a=1&b=2'")]
    [InlineData("curl \\\"https://example.test/?a=1;b=2|c\\\"")]
    public void A_separator_inside_quotes_does_not_start_another_command(string command)
    {
        Allow("curl");

        Assert.DoesNotContain(Read(Reader(), Exec($$"""{cmd:"{{command}}",sandbox_permissions:"require_escalated"}""")), p => p is AttentionRaised);
    }

    [Fact]
    public void Fields_in_single_quotes_are_read_too()
    {
        Allow("git", "ls-remote");

        Assert.DoesNotContain(Read(Reader(), Exec("""{cmd:'git ls-remote origin',sandbox_permissions:'require_escalated'}""")), p => p is AttentionRaised);
        Assert.Contains(new AttentionRaised(AttentionKind.PermissionPrompt, "Push Simon's fix?"),
            Read(Reader(), Exec("""{cmd:'git push',sandbox_permissions:'require_escalated',justification:'Push Simon\'s fix?'}""")));
    }

    // Codex review of #127: only the call's own fields count, never the same words inside a quoted value.
    [Fact]
    public void Escalation_words_inside_a_command_do_not_make_it_ask()
    {
        var payloads = Read(Reader(), Exec("""{cmd:"grep -rn sandbox_permissions:'require_escalated' logs"}"""));

        Assert.DoesNotContain(payloads, p => p is AttentionRaised);
    }

    [Fact]
    public void A_justification_that_quotes_a_command_field_does_not_replace_the_real_command()
    {
        Allow("git", "status");

        var payloads = Read(Reader(), Exec("""{justification:"Unlike cmd:'git status', this pushes",cmd:"git push",sandbox_permissions:"require_escalated"}"""));

        Assert.Contains(new AttentionRaised(AttentionKind.PermissionPrompt, "Unlike cmd:'git status', this pushes"), payloads);
    }
}
