using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Tests.Codex;

/// <summary>
/// Point 1 of Simon's review (2026-12-06): a Codex session started outside any repository belongs to the repository of
/// its first command there. Simon, 2026-12-09: once a session belongs to a repository, it keeps that repository's name;
/// only a move between that repository's own worktrees follows the session. A command runs in its <c>workdir</c>, or
/// else in the turn's <c>cwd</c>.
/// </summary>
public sealed class CodexLocationTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("switchboard-codex-git-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Repository(string name, string branch = "main")
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), $"ref: refs/heads/{branch}\n");
        return path;
    }

    /// <summary>A linked worktree of <paramref name="repository"/>, as <c>git worktree add</c> lays it out.</summary>
    private string Worktree(string repository, string name, string branch)
    {
        var admin = Directory.CreateDirectory(Path.Combine(repository, ".git", "worktrees", name)).FullName;
        File.WriteAllText(Path.Combine(admin, "HEAD"), $"ref: refs/heads/{branch}\n");
        File.WriteAllText(Path.Combine(admin, "commondir"), "../..\n");
        var path = Directory.CreateDirectory(Path.Combine(repository, ".worktrees", name)).FullName;
        File.WriteAllText(Path.Combine(path, ".git"), $"gitdir: {admin}\n");
        return path;
    }

    private static string Line(string type, object payload) =>
        JsonSerializer.Serialize(new { timestamp = "2026-12-06T08:00:00Z", type, payload });

    private static string Exec(string callId, string? workdir) => Line("response_item", new
    {
        type = "custom_tool_call",
        call_id = callId,
        name = "exec",
        input = workdir is null
            ? "text(await tools.exec_command({cmd:\"git status\"}));"
            : $"text(await tools.exec_command({{\"cmd\":\"git status\",\"workdir\":{JsonSerializer.Serialize(workdir)}}}));",
    });

    private static List<EventPayload> Read(CodexRolloutReader reader, string line) => [.. reader.Read(line).Select(e => e.Payload)];

    [Fact]
    public void A_session_started_in_a_repository_belongs_to_it_on_its_current_branch()
    {
        var skills = Repository("skills", branch: "feat/x");

        var payloads = Read(new CodexRolloutReader("s"), Line("session_meta", new { cwd = skills, git = new { branch = "main" } }));

        Assert.Equal([new SessionStarted(AgentKind.Codex, skills, "feat/x", skills)], payloads);
    }

    [Fact]
    public void A_session_started_in_a_subfolder_keeps_that_folder_as_where_it_was_launched()
    {
        var skills = Repository("skills");
        var scripts = Directory.CreateDirectory(Path.Combine(skills, "scripts")).FullName;

        var payloads = Read(new CodexRolloutReader("s"), Line("session_meta", new { cwd = scripts }));

        Assert.Equal([new SessionStarted(AgentKind.Codex, skills, "main", skills, scripts)], payloads);
    }

    [Fact]
    public void A_session_started_on_a_detached_head_shows_no_branch()
    {
        var skills = Repository("skills");
        File.WriteAllText(Path.Combine(skills, ".git", "HEAD"), "3f1f1e0f9a013f1f1e0f9a013f1f1e0f9a013f1f\n");

        var payloads = Read(new CodexRolloutReader("s"), Line("session_meta", new { cwd = skills, git = new { branch = "main" } }));

        Assert.Equal([new SessionStarted(AgentKind.Codex, skills, null, skills)], payloads);
    }

    [Fact]
    public void A_command_in_another_repository_keeps_the_session_in_its_own()
    {
        // Simon's plugins session was renamed "skills" after reading skill files there (2026-12-09).
        var plugins = Repository("plugins");
        var skills = Repository("skills");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = plugins }));

        Assert.IsType<ToolCallStarted>(Assert.Single(Read(reader, Exec("call_1", skills))));
    }

    [Fact]
    public void A_command_in_a_worktree_of_its_own_repository_moves_the_session_there()
    {
        var plugins = Repository("plugins");
        var worktree = Worktree(plugins, "actions-dependency-update", "chore/actions-dependency-update");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = plugins }));

        var payloads = Read(reader, Exec("call_1", worktree));

        Assert.Equal(new LocationChanged(worktree, "chore/actions-dependency-update", plugins), payloads[1]);
    }

    [Fact]
    public void A_session_started_outside_any_repository_moves_to_the_repository_of_its_first_command()
    {
        var voxa = Repository("Voxa", branch: "fix/retry");
        var skills = Repository("skills");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" })); // Outside any repository.

        var payloads = Read(reader, Exec("call_1", Path.Combine(voxa, "backend")));

        Assert.IsType<ToolCallStarted>(payloads[0]);
        Assert.Equal(new LocationChanged(voxa, "fix/retry", voxa), payloads[1]);
        Assert.Equal(2, payloads.Count);
        Assert.IsType<ToolCallStarted>(Assert.Single(Read(reader, Exec("call_2", skills)))); // From then on, Voxa's.
    }

    [Fact]
    public void A_command_without_a_workdir_runs_in_the_turns_folder()
    {
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = weather }));

        var payloads = Read(reader, Exec("call_1", workdir: null));

        Assert.Equal(new LocationChanged(weather, "main", weather), payloads[1]);
    }

    [Fact]
    public void A_command_in_the_same_repository_changes_nothing()
    {
        var voxa = Repository("Voxa");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = voxa }));

        Assert.IsType<ToolCallStarted>(Assert.Single(Read(reader, Exec("call_1", Path.Combine(voxa, "frontend")))));
    }

    [Fact]
    public void A_command_outside_any_repository_keeps_the_session_where_it_is()
    {
        var voxa = Repository("Voxa");
        const string scratch = "/usr/bin"; // Outside any repository, unlike the test run's temporary folder.
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = voxa }));

        Assert.IsType<ToolCallStarted>(Assert.Single(Read(reader, Exec("call_1", scratch))));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData(null)] // No arguments at all.
    public void Command_arguments_that_cannot_be_read_move_nothing_and_are_not_an_error(string? arguments)
    {
        var voxa = Repository("Voxa");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = voxa }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = Repository("Weather_Station") })); // Not a fallback.

        var payload = Assert.Single(Read(reader, Line("response_item", new { type = "function_call", call_id = "c", name = "exec_command", arguments })));

        Assert.IsType<ToolCallStarted>(payload);
    }

    [Fact]
    public void A_workdir_that_cannot_be_read_moves_nothing_rather_than_falling_back_to_the_turn()
    {
        var voxa = Repository("Voxa");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = voxa }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = Repository("Weather_Station") }));

        var numeric = Read(reader, Line("response_item", new { type = "function_call", call_id = "a", name = "exec_command", arguments = "{\"cmd\":\"ls\",\"workdir\":7}" }));
        var unquoted = Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "b", name = "exec", input = "text(await tools.exec_command({cmd:\"ls\",workdir:here}));" }));

        Assert.IsType<ToolCallStarted>(Assert.Single(numeric));
        Assert.IsType<ToolCallStarted>(Assert.Single(unquoted));
    }

    [Theory]
    [InlineData("text(await tools.exec_command({cmd:\"echo {workdir:foo}\"}));")]
    [InlineData("text(await tools.exec_command({cmd:\"printf \\\"a, workdir: \\\\\"x\\\\\"\\\"\"}));")]
    [InlineData("text(await tools.exec_command({\"cmd\":\"ls\",\"env\":{\"workdir\":\"/elsewhere\"}}));")]
    public void Workdir_text_that_is_not_the_commands_own_key_is_ignored(string input)
    {
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = weather }));

        var payloads = Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input }));

        Assert.Equal(new LocationChanged(weather, "main", weather), payloads[1]);
    }

    [Theory]
    [InlineData("text(await tools.exec_command({cmd:\"ls\",workdir:\"/x\"")]
    [InlineData("text(await tools.exec_command(options));")]
    [InlineData("text(await tools.exec_command({cmd:\"ls\",workdir:'/x'}));")]
    [InlineData("text(await tools.exec_command({cmd}));")]
    [InlineData("text(await tools.exec_command({cmd:\"ls\",workdir:\"\"}));")]
    public void Arguments_the_reader_cannot_follow_move_nothing(string input)
    {
        var voxa = Repository("Voxa");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = voxa }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = Repository("Weather_Station") }));

        var payload = Assert.Single(Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input })));

        Assert.IsType<ToolCallStarted>(payload);
    }

    [Fact]
    public void A_call_named_inside_the_commands_text_is_not_the_command()
    {
        var voxa = Repository("Voxa");
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = weather }));
        var input = "text(await tools.exec_command({cmd:'echo exec_command({workdir:" + JsonSerializer.Serialize(voxa) + "})'}));";

        var payloads = Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input }));

        Assert.Equal(new LocationChanged(weather, "main", weather), payloads[1]);
    }

    [Theory]
    [InlineData("text('tools.exec_command({workdir:\"{0}\"})');")]
    [InlineData("// tools.exec_command({workdir:\"{0}\"})\ntext(1);")]
    [InlineData("/* tools.exec_command({workdir:\"{0}\"}) */ text(1);")]
    public void A_call_that_is_only_text_or_a_comment_runs_no_command(string template)
    {
        var voxa = Repository("Voxa");
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = weather }));
        var input = template.Replace("{0}", voxa, StringComparison.Ordinal);

        var payload = Assert.Single(Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input })));

        Assert.IsType<ToolCallStarted>(payload);
    }

    [Theory]
    [InlineData("other_tool", "text(await tools.exec_command({cmd:\"ls\",workdir:\"{0}\"}));")]
    [InlineData("exec", "const exec_command = (o) => o; exec_command({workdir:\"{0}\"});")]
    public void Only_the_exec_tools_own_command_call_moves_the_session(string tool, string template)
    {
        var voxa = Repository("Voxa");
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = weather }));
        var input = template.Replace("{0}", voxa, StringComparison.Ordinal);

        var payload = Assert.Single(Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = tool, input })));

        Assert.IsType<ToolCallStarted>(payload);
    }

    [Theory]
    [InlineData("if (false) { text(await tools.exec_command({cmd:\"ls\",workdir:\"{0}\"})); }")]
    [InlineData("async function later() { await tools.exec_command({cmd:\"ls\",workdir:\"{0}\"}); }")]
    public void A_call_inside_a_block_may_never_run_so_it_moves_nothing(string template)
    {
        var voxa = Repository("Voxa");
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = weather }));
        var input = template.Replace("{0}", voxa, StringComparison.Ordinal);

        var payload = Assert.Single(Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input })));

        Assert.IsType<ToolCallStarted>(payload);
    }

    [Fact]
    public void A_command_that_only_mentions_workdir_runs_in_the_turns_folder()
    {
        var weather = Repository("Weather_Station");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" }));
        Read(reader, Line("turn_context", new { model = "gpt-5.5", cwd = weather }));

        var payloads = Read(reader, Line("response_item", new { type = "custom_tool_call", call_id = "a", name = "exec", input = "text(await tools.exec_command({cmd:\"grep workdir README.md\"}));" }));

        Assert.Equal(new LocationChanged(weather, "main", weather), payloads[1]);
    }

    [Fact]
    public void A_function_call_to_exec_command_moves_the_session_too()
    {
        var voxa = Repository("Voxa");
        var reader = new CodexRolloutReader("s");
        Read(reader, Line("session_meta", new { cwd = "/usr/bin" }));

        var payloads = Read(reader, Line("response_item", new
        {
            type = "function_call",
            call_id = "call_1",
            name = "exec_command",
            arguments = JsonSerializer.Serialize(new { cmd = "ls", workdir = voxa }),
        }));

        Assert.Equal(new LocationChanged(voxa, "main", voxa), payloads[1]);
    }
}
