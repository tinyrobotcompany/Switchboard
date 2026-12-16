using System.Diagnostics;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Terminals;

namespace Switchboard.Infrastructure.Tests.Terminals;

/// <summary>
/// Integration tests against a real tmux server on a throwaway socket (ADR-0002). The "agents" are `sh`, never a
/// real Claude Code or Codex.
/// </summary>
public sealed class TmuxTerminalHostTests : IDisposable
{
    private readonly string socket = $"switchboard-test-{Guid.NewGuid():N}";
    private readonly string project = Directory.CreateTempSubdirectory("switchboard-project-").FullName;

    private TmuxTerminalHost Host(params string[] command) => new(new TmuxOptions
    {
        Socket = socket,
        Commands = new Dictionary<AgentKind, IReadOnlyList<string>>
        {
            [AgentKind.ClaudeCode] = command.Length > 0 ? command : ["sh"],
            [AgentKind.Codex] = ["sh"],
        },
        NewSessionArguments = new Dictionary<AgentKind, IReadOnlyList<string>>(), // sh takes no session id.
    });

    public void Dispose()
    {
        // tmux leaves its socket file behind, even after kill-server or when the last session ends, so the test
        // removes it from tmux's socket folder: $TMUX_TMPDIR (or /tmp)/tmux-<uid>/<socket>.
        Tmux("-L", socket, "kill-server");
        var uid = Run("id", "-u").Output.Trim();
        File.Delete(Path.Combine(Environment.GetEnvironmentVariable("TMUX_TMPDIR") ?? "/tmp", $"tmux-{uid}", socket));
        Directory.Delete(project, recursive: true);
    }

    [Fact]
    public async Task Starts_the_agent_in_a_detached_session_in_the_project_folder()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 120, 40), CancellationToken.None);

        var listed = Assert.Single(await Host().ListAsync(CancellationToken.None));
        Assert.Equal(started, listed);
        Assert.True(Guid.TryParseExact(started.Id, "D", out _));
        Assert.Equal(AgentKind.ClaudeCode, started.Agent);
        Assert.Equal(project, started.ProjectDirectory);
        Assert.InRange(started.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal("120x40", Tmux("-L", socket, "display-message", "-p", "-t", $"={started.Id}:", "#{window_width}x#{window_height}").Output.Trim());
    }

    // ADR-0008: approvals are read from what the agent's terminal shows.
    [Fact]
    public async Task Reads_the_text_the_terminal_shows_with_long_lines_whole()
    {
        var question = "Allow GitHub to create a pull request in tinyrobotcompany/Switchboard for this branch?";
        var started = await Host("sh", "-c", $"printf '%s\\n' '{question}' '› 1. Allow'; sleep 60")
            .StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 40, 20), CancellationToken.None);

        var screen = await Eventually(() => Host().ScreenAsync(started.Id, CancellationToken.None), text => text?.Contains("1. Allow") == true);

        Assert.Contains(question, screen); // Wrapped by the 40-column terminal, joined again.
    }

    // #171 (ADR-0011): the planner's notice line is typed exactly as it is, then Enter; tmux reads none of it.
    [Theory]
    [InlineData("Simon replied in the Plan tab. Read the plan state file.")]
    [InlineData("-l #{session_name} $(id) ; Enter")]
    public async Task Types_a_line_exactly_as_it_is_then_Enter(string line)
    {
        var started = await Host("sh", "-c", "IFS= read -r line; printf 'GOT[%s]\\n' \"$line\"; sleep 60")
            .StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 120, 20), CancellationToken.None);

        Assert.True(await Host().TypeLineAsync(started.Id, line, CancellationToken.None));

        await Eventually(() => Host().ScreenAsync(started.Id, CancellationToken.None), text => text?.Contains($"GOT[{line}]") == true);
    }

    [Fact]
    public async Task A_line_is_typed_only_into_a_terminal_Switchboard_runs_and_never_with_control_characters()
    {
        Assert.False(await Host().TypeLineAsync(Guid.NewGuid().ToString("D"), "x", CancellationToken.None));
        Assert.False(await Host().TypeLineAsync("not-an-id", "x", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => Host().TypeLineAsync(Guid.NewGuid().ToString("D"), "a\nb", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => Host().TypeLineAsync(Guid.NewGuid().ToString("D"), "", CancellationToken.None));
    }

    [Fact]
    public async Task A_terminal_Switchboard_does_not_run_has_no_screen_to_read()
    {
        Assert.Null(await Host().ScreenAsync(Guid.NewGuid().ToString("D"), CancellationToken.None));
        Assert.Null(await Host().ScreenAsync("not-an-id", CancellationToken.None));
    }

    // Simon, 2026-12-10: a Codex terminal could not be scrolled up. Full screen, Codex left tmux no scrollback.
    [Fact]
    public void Codex_runs_inline_so_its_output_stays_in_the_scrollback()
    {
        Assert.Equal(["codex", "--no-alt-screen"], new TmuxOptions().Commands[AgentKind.Codex]);
    }

    [Fact]
    public async Task The_mouse_wheel_scrolls_back_through_a_long_history()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        Assert.Equal("on", Tmux("-L", socket, "show-options", "-gv", "mouse").Output.Trim());
        Assert.Equal("50000", Tmux("-L", socket, "display-message", "-p", "-t", $"={started.Id}:", "#{history_limit}").Output.Trim());
    }

    [Theory]
    [InlineData(AgentKind.ClaudeCode, "--resume")]
    [InlineData(AgentKind.Codex, "resume")]
    public async Task A_resume_runs_the_agent_with_its_resume_arguments_and_the_session_id(AgentKind agent, string resume)
    {
        // A stand-in agent that writes the arguments it was given, so the test sees exactly what tmux ran.
        var received = Path.Combine(project, "arguments");
        string[] stand = ["sh", "-c", "printf '%s\\n' \"$@\" > \"$0\"; exec sleep 30", received];
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = stand, [AgentKind.Codex] = stand },
        });
        const string session = "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f";

        var started = await host.StartAsync(new TerminalStart(agent, project, 80, 24, Resume: session), CancellationToken.None);

        var arguments = await Eventually(() => Task.FromResult(File.Exists(received) ? File.ReadAllText(received) : ""), text => text.Length > 0);
        Assert.Equal($"{resume}\n{session}\n", arguments);
        Assert.Equal(session, started.SessionId); // The terminal runs the session it resumed.
    }

    [Fact]
    public async Task A_new_Claude_Code_terminal_runs_a_session_id_Switchboard_chose_and_keeps_it()
    {
        var received = Path.Combine(project, "arguments");
        string[] stand = ["sh", "-c", "printf '%s\\n' \"$@\" > \"$0\"; exec sleep 30", received];
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = stand },
        });

        var started = await host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);

        Assert.True(Guid.TryParseExact(started.SessionId, "D", out _));
        var arguments = await Eventually(() => Task.FromResult(File.Exists(received) ? File.ReadAllText(received) : ""), text => text.Length > 0);
        Assert.Equal($"--session-id\n{started.SessionId}\n", arguments);
        Assert.Equal(started, Assert.Single(await Host().ListAsync(CancellationToken.None))); // A restarted Switchboard knows it too.
    }

    [Fact]
    public async Task A_planner_starts_in_the_terminal_chosen_for_it_with_its_first_message_as_one_argument()
    {
        // The planner's terminal is named before it starts (the plan records it), and its first message reaches the
        // agent as one argument, never through a shell (Switchboard #170).
        var received = Path.Combine(project, "arguments");
        string[] stand = ["sh", "-c", "printf '%s\\n' \"$@\" > \"$0\"; exec sleep 30", received];
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = stand },
        });
        const string terminal = "0c9a2d1e-5b7f-4e3a-9c1d-2f4e6a8b0c1d";
        const string message = "Use the plan skill: Switchboard started the plan in /state/plans/plant-care; `$(id)` stays text.";

        var started = await host.StartAsync(
            new TerminalStart(AgentKind.ClaudeCode, project, 80, 24, Id: terminal, FirstMessage: message), CancellationToken.None);

        Assert.Equal(terminal, started.Id);
        var arguments = await Eventually(() => Task.FromResult(File.Exists(received) ? File.ReadAllText(received) : ""), text => text.Length > 0);
        Assert.Equal($"--session-id\n{started.SessionId}\n{message}\n", arguments);
    }

    [Theory]
    [InlineData("start the plan;")]
    [InlineData("first ; second")]
    [InlineData(";")]
    [InlineData(@"ends in a kept \;")]
    public async Task A_first_message_reaches_the_agent_unchanged_whatever_semicolons_it_holds(string message)
    {
        // R1 (#170 rules): tmux reads an argument ending in ";" as the end of its command, so the message is passed as a literal.
        var received = Path.Combine(project, "arguments");
        string[] stand = ["sh", "-c", "printf '%s\\n' \"$@\" > \"$0\"; exec sleep 30", received];
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = stand },
        });

        await host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24, FirstMessage: message), CancellationToken.None);

        var arguments = await Eventually(() => Task.FromResult(File.Exists(received) ? File.ReadAllText(received) : ""), text => text.Length > 0);
        Assert.Equal($"{message}\n", arguments);
    }

    [Fact]
    public async Task A_chosen_id_already_in_use_is_refused_and_the_terminal_holding_it_keeps_running()
    {
        // R3 (#170 rules): a failed start ends only a session it created, never the one that already holds the id.
        var first = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        await Assert.ThrowsAsync<TmuxException>(() => Host().StartAsync(
            new TerminalStart(AgentKind.Codex, project, 80, 24, Id: first.Id), CancellationToken.None));

        Assert.Equal(first.Id, Assert.Single(await Host().ListAsync(CancellationToken.None)).Id);
    }

    [Fact]
    public async Task A_duplicate_id_that_tmux_reports_never_ends_the_terminal_holding_it()
    {
        // R3, the race: the id is taken between the check and new-session (a stand-in tmux hides it from the check).
        var first = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);
        var wrapper = Path.Combine(project, "tmux-hides-until-start");
        var asked = Path.Combine(project, "asked");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = new-session ] && touch '{asked}'\n  [ \"$a\" = list-sessions ] && [ ! -e '{asked}' ] && exit 0\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        await Assert.ThrowsAsync<TmuxException>(() => host.StartAsync(
            new TerminalStart(AgentKind.Codex, project, 80, 24, Id: first.Id), CancellationToken.None));

        Assert.Equal(first.Id, Assert.Single(await Host().ListAsync(CancellationToken.None)).Id);
    }

    [Theory]
    [InlineData("not-a-guid", null)]
    [InlineData(null, "two\nlines")]
    [InlineData(null, "--help")] // R2: a caller's text never becomes an option of the agent.
    [InlineData(null, "-p")]
    public async Task A_planner_start_with_an_id_that_is_not_one_or_a_message_with_control_characters_is_refused(string? terminal, string? message)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Host().StartAsync(
            new TerminalStart(AgentKind.ClaudeCode, project, 80, 24, Id: terminal, FirstMessage: message), CancellationToken.None));
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_session_recorded_for_a_terminal_is_kept_in_tmux_so_a_restart_knows_it()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);
        const string session = "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f";

        Assert.True(await Host().RecordSessionAsync(started.Id, session, CancellationToken.None));

        Assert.Equal(session, Assert.Single(await Host().ListAsync(CancellationToken.None)).SessionId); // A fresh host reads it.
    }

    [Fact]
    public async Task Recording_a_session_for_a_terminal_that_is_gone_changes_nothing()
    {
        Assert.False(await Host().RecordSessionAsync("6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01", "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f", CancellationToken.None));
    }

    [Fact]
    public async Task Only_a_session_id_can_be_recorded()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentException>(() => Host().RecordSessionAsync(started.Id, "not a session", CancellationToken.None));
    }

    [Fact]
    public async Task A_new_Codex_terminal_does_not_know_its_session_yet()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        Assert.Null(started.SessionId); // Codex chooses it; the page matches it by folder and time.
    }

    [Fact]
    public async Task A_resume_for_an_agent_without_resume_arguments_is_refused_with_a_clear_message()
    {
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] },
            ResumeArguments = new Dictionary<AgentKind, IReadOnlyList<string>>(),
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(
            new TerminalStart(AgentKind.Codex, project, 80, 24, Resume: "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f"), CancellationToken.None));

        Assert.Equal("No resume is configured for Codex.", error.Message);
    }

    [Theory]
    [InlineData("not-a-session")]
    [InlineData("3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f; rm -rf ~")]
    public async Task A_resume_of_anything_but_a_session_id_is_refused(string session)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24, Resume: session), CancellationToken.None));

        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_new_host_on_the_same_socket_adopts_the_sessions_of_an_earlier_start()
    {
        var claude = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        var codex = await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        // A separate instance stands for Switchboard after a restart: tmux kept the agents running.
        var adopted = await Host().ListAsync(CancellationToken.None);

        Assert.Equal(new[] { claude, codex }.OrderBy(t => t.Id), adopted.OrderBy(t => t.Id));
    }

    [Fact]
    public async Task An_agent_that_exits_ends_its_terminal_which_leaves_the_list()
    {
        // Simon's decision on issue #24 (2026-12-06): a finished agent closes its terminal at once.
        var host = Host("sh", "-c", "sleep 1; exit 0");
        var started = await host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        Assert.Equal([started], await host.ListAsync(CancellationToken.None));

        var left = await Eventually(() => host.ListAsync(CancellationToken.None), list => list.Count == 0);

        Assert.Empty(left);
    }

    [Fact]
    public async Task A_terminal_kept_open_by_an_earlier_version_is_closed_once_its_agent_has_ended()
    {
        // Before issue #24 was decided, terminals were started with remain-on-exit on, so a finished one stays.
        var host = Host("sh", "-c", "exit 0");
        var kept = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        Tmux("-L", socket, "set-option", "-w", "-t", $"={kept.Id}:", "remain-on-exit", "on");
        Tmux("-L", socket, "respawn-pane", "-k", "-t", $"={kept.Id}:", "sh -c 'exit 0'");
        await Eventually(() => Task.FromResult(Tmux("-L", socket, "display-message", "-p", "-t", $"={kept.Id}:", "#{pane_dead}").Output.Trim()), dead => dead == "1");

        Assert.Empty(await host.ListAsync(CancellationToken.None));
        Assert.NotEqual(0, Tmux("-L", socket, "has-session", "-t", $"={kept.Id}").Exit); // Closed, not only hidden.
    }

    [Fact]
    public async Task A_start_that_fails_because_the_agent_already_ended_is_reported_the_same_way()
    {
        // A stand-in tmux whose start fails as if the agent ended before the options were set, then lists nothing.
        var wrapper = Path.Combine(project, "tmux-start-raced");
        ExecutableScript.Write(wrapper, "#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = list-sessions ] && exit 0\n  [ \"$a\" = new-session ] && { echo \"can't find session\" >&2; exit 1; }\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Equal("The agent ended as soon as it started. Check that it runs in a normal terminal.", error.Message);
    }

    [Fact]
    public async Task A_start_whose_terminal_cannot_be_listed_afterwards_is_a_failure_and_leaves_no_agent_running()
    {
        // A stand-in tmux that starts the session, then fails every listing after it (#170 review): the start is
        // reported as failed, so the agent it started must not be left running.
        var wrapper = Path.Combine(project, "tmux-list-fails");
        var started = Path.Combine(project, "started");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = new-session ] && touch '{started}'\n  [ \"$a\" = list-sessions ] && [ -e '{started}' ] && {{ echo 'list failed' >&2; exit 1; }}\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_start_that_times_out_after_tmux_made_the_session_leaves_no_agent_running()
    {
        // Codex review of #195: a stand-in tmux that makes the session, then does not answer. The start is reported as
        // failed, so the agent it started must be ended rather than left running unseen.
        var wrapper = Path.Combine(project, "tmux-start-hangs");
        ExecutableScript.Write(wrapper, "#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = new-session ] && { tmux \"$@\"; exec sleep 30; }\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Timeout = TimeSpan.FromSeconds(2), Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Equal("tmux did not answer within 2 s.", error.Message);
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_failed_start_reports_its_own_failure_even_when_ending_the_agent_also_fails()
    {
        // The agent is ended on a best-effort basis: a kill-session that does not answer never hides why the start failed.
        var wrapper = Path.Combine(project, "tmux-list-and-kill-fail");
        var started = Path.Combine(project, "started-2");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = new-session ] && touch '{started}'\n  [ \"$a\" = list-sessions ] && [ -e '{started}' ] && {{ echo 'list failed' >&2; exit 1; }}\n  [ \"$a\" = kill-session ] && exec sleep 30\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Timeout = TimeSpan.FromSeconds(2), Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Contains("list failed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tmux_that_cannot_be_run_is_a_terminal_host_failure_that_says_so()
    {
        // tmux missing from the machine is a failure Switchboard explains, never an unhandled error (#170 review).
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = Path.Combine(project, "no-tmux-here") });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.StartsWith("tmux could not be run", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_that_tmux_reports_as_failed_is_a_failure_and_leaves_no_agent_running()
    {
        // A stand-in tmux that starts the session but then reports an error, as when a later step of the start fails.
        var wrapper = Path.Combine(project, "tmux-start-partly-failed");
        ExecutableScript.Write(wrapper, "#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = new-session ] && { tmux \"$@\"; echo 'set-option: bad value' >&2; exit 1; }\ndone\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Equal("tmux new-session failed with exit code 1: set-option: bad value", error.Message);
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_agent_that_ends_as_soon_as_it_starts_is_reported()
    {
        // A stand-in tmux that runs every command but lists no session, as when the agent has already ended.
        var wrapper = Path.Combine(project, "tmux-agent-gone");
        ExecutableScript.Write(wrapper, "#!/bin/sh\nfor a in \"$@\"; do [ \"$a\" = list-sessions ] && exit 0; done\nexec tmux \"$@\"\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.Codex] = ["sh"] } });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Equal("The agent ended as soon as it started. Check that it runs in a normal terminal.", error.Message);
    }

    [Fact]
    public async Task Stopping_ends_that_session_only()
    {
        var host = Host();
        var kept = await host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        var stopped = await host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);

        Assert.True(await host.StopAsync(stopped.Id, CancellationToken.None));

        Assert.Equal([kept], await host.ListAsync(CancellationToken.None));
        Assert.False(await host.StopAsync(stopped.Id, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-session")]
    [InlineData("{0}:0")] // A tmux target with a window would otherwise resolve.
    public async Task Stopping_something_that_is_not_a_session_id_changes_nothing(string id)
    {
        var host = Host();
        var running = await host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);

        Assert.False(await host.StopAsync(string.Format(id, running.Id), CancellationToken.None));
        Assert.Equal([running], await host.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Listing_before_any_agent_has_started_is_empty()
    {
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Sessions_that_Switchboard_did_not_start_are_not_listed()
    {
        var started = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);

        // For example one Simon added by hand with `tmux -L switchboard new-session` to Switchboard's server.
        Tmux("-L", socket, "-f", "/dev/null", "new-session", "-d", "-s", "by-hand", "--", "sh");

        Assert.Equal([started], await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_tmux_server_on_the_socket_that_Switchboard_did_not_create_is_refused()
    {
        // Started by hand before Switchboard, so it may run with Simon's ~/.tmux.conf.
        Tmux("-L", socket, "-f", "/dev/null", "new-session", "-d", "-s", "by-hand", "--", "sh");
        var host = Host();

        var refused = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None));
        await Assert.ThrowsAsync<TmuxException>(() => host.ListAsync(CancellationToken.None));

        Assert.Contains($"tmux -L {socket} kill-server", refused.Message);
        Assert.Equal("by-hand", Tmux("-L", socket, "list-sessions", "-F", "#{session_name}").Output.Trim());
    }

    [Fact]
    public async Task The_project_folder_reaches_tmux_as_one_argument_and_is_never_run_by_a_shell()
    {
        var folder = Path.Combine(project, "a folder; $(touch injected) `touch injected`");
        Directory.CreateDirectory(folder);

        var started = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, folder, 80, 24), CancellationToken.None);

        Assert.Equal(folder, started.ProjectDirectory);
        Assert.False(File.Exists(Path.Combine(project, "injected")));
        Assert.False(File.Exists(Path.Combine(folder, "injected")));
    }

    // tmux reads an argument that ends in ";" as the end of its command, so such a folder failed to start (security
    // review of the watch slice, issue #37). It never ran anything: the text after it is Switchboard's own.
    [Theory]
    [InlineData("ends with;")]
    [InlineData(@"ends with\;")]
    public async Task A_project_folder_that_ends_in_a_semicolon_starts_there(string name)
    {
        var folder = Path.Combine(project, name);
        Directory.CreateDirectory(folder);

        var started = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, folder, 80, 24), CancellationToken.None);

        Assert.Equal(folder, started.ProjectDirectory);
        // tmux reports the real path (/private/var for /var on macOS), so the folder is recognised by its own name.
        Assert.EndsWith($"/{name}", Tmux("-L", socket, "display-message", "-p", "-t", $"={started.Id}:", "#{pane_current_path}").Output.Trim(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("relative/folder")]
    [InlineData("/no/such/folder/for/switchboard")]
    public async Task A_project_folder_that_is_not_an_existing_absolute_path_is_refused(string folder)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, folder, 80, 24), CancellationToken.None));
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_project_folder_with_a_control_character_is_refused()
    {
        // tmux lists one session per line, so a newline in the folder would split its record.
        var folder = Path.Combine(project, "two\nlines");
        Directory.CreateDirectory(folder);

        await Assert.ThrowsAsync<ArgumentException>(
            () => Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, folder, 80, 24), CancellationToken.None));
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Stopping_a_session_that_ends_while_it_is_being_stopped_returns_false()
    {
        // A stand-in tmux ends the session just before Switchboard's own kill-session runs, as a second stop
        // request or Simon's own `tmux kill-session` would.
        var wrapper = Path.Combine(project, "tmux-racing-a-stop");
        ExecutableScript.Write(wrapper, "#!/bin/sh\nfor a in \"$@\"; do [ \"$a\" = kill-session ] && tmux \"$@\"; done\nexec tmux \"$@\"\n");
        var running = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        var racing = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });

        Assert.False(await racing.StopAsync(running.Id, CancellationToken.None));
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(0, 24)]
    [InlineData(80, 0)]
    [InlineData(1001, 24)]
    public async Task A_terminal_size_outside_1_to_1000_is_refused(int columns, int rows)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, columns, rows), CancellationToken.None));
    }

    [Fact]
    public async Task The_default_tmux_server_is_never_used()
    {
        var before = Tmux("list-sessions", "-F", "#{session_name}");

        await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);

        Assert.Equal(before, Tmux("list-sessions", "-F", "#{session_name}"));
    }

    [Fact]
    public async Task A_start_cancelled_before_it_reaches_tmux_starts_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), cancelled.Token));

        await Task.Delay(300); // A tmux process started anyway would have created its session by now.
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_cancelled_call_ends_its_tmux_process_instead_of_leaving_it_running()
    {
        // A stand-in tmux that hangs and records its process id.
        var pidFile = Path.Combine(project, "tmux.pid");
        var wrapper = Path.Combine(project, "tmux-that-hangs");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\necho $$ > '{pidFile}'\nexec sleep 30\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });
        using var cancel = new CancellationTokenSource();

        var listing = host.ListAsync(cancel.Token);
        await Eventually(() => Task.FromResult(File.Exists(pidFile) && File.ReadAllText(pidFile).Trim().Length > 0), started => started);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listing);
        var pid = File.ReadAllText(pidFile).Trim();
        Assert.True(await Eventually(() => Task.FromResult(Run("kill", "-0", pid).Exit != 0), gone => gone), "the hung tmux process is still running");
    }

    [Fact]
    public async Task A_tmux_that_does_not_answer_in_time_is_ended_and_reported()
    {
        var pidFile = Path.Combine(project, "tmux.pid");
        var wrapper = Path.Combine(project, "tmux-that-hangs");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\necho $$ >> '{pidFile}'\nexec sleep 30\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper, Timeout = TimeSpan.FromMilliseconds(300) });

        var start = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None));
        var stop = await Assert.ThrowsAsync<TmuxException>(
            () => host.StopAsync("6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01", CancellationToken.None));

        Assert.Equal("tmux did not answer within 0.3 s.", start.Message);
        Assert.Equal("tmux did not answer within 0.3 s.", stop.Message);
        // Under heavy load tmux may be ended before it records its id; then there is nothing left to check.
        foreach (var pid in File.Exists(pidFile) ? File.ReadAllLines(pidFile) : [])
        {
            Assert.True(await Eventually(() => Task.FromResult(Run("kill", "-0", pid).Exit != 0), gone => gone), "a hung tmux process is still running");
        }
    }

    [Fact]
    public async Task A_stop_cancelled_before_it_reaches_tmux_changes_nothing()
    {
        var running = await Host().StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Host().StopAsync(running.Id, cancelled.Token));

        Assert.Equal([running], await Host().ListAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("show-option")]
    [InlineData("list-sessions")]
    public async Task A_server_that_exits_as_it_is_asked_means_no_agents_are_left(string command)
    {
        // When the last agent ends, the server exits; a call made at that moment gets this answer from tmux.
        var wrapper = Path.Combine(project, "tmux-server-exiting");
        ExecutableScript.Write(wrapper, $"#!/bin/sh\nfor a in \"$@\"; do\n  [ \"$a\" = {command} ] && {{ echo 'server exited unexpectedly' >&2; exit 1; }}\ndone\nexec tmux \"$@\"\n");
        await Host().StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None);
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });

        Assert.Empty(await host.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_connection_error_other_than_no_server_is_reported_not_taken_for_no_agents()
    {
        var wrapper = Path.Combine(project, "tmux-without-permission");
        ExecutableScript.Write(wrapper, "#!/bin/sh\necho 'error connecting to /tmp/tmux-0/switchboard (Permission denied)' >&2\nexit 1\n");
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });

        var error = await Assert.ThrowsAsync<TmuxException>(() => host.ListAsync(CancellationToken.None));

        Assert.Contains("Permission denied", error.Message);
    }

    [Fact]
    public async Task An_agent_without_a_configured_command_is_refused_with_a_clear_message()
    {
        var host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = [] },
        });

        var claude = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None));
        var codex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.StartAsync(new TerminalStart(AgentKind.Codex, project, 80, 24), CancellationToken.None));

        Assert.Contains("ClaudeCode", claude.Message);
        Assert.Contains("Codex", codex.Message);
        Assert.Empty(await Host().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_tmux_failure_is_reported_with_its_message()
    {
        var host = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = "false" });

        var error = await Assert.ThrowsAsync<TmuxException>(
            () => host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, 80, 24), CancellationToken.None));

        Assert.Contains("exit code 1", error.Message);
        Assert.IsAssignableFrom<TerminalHostException>(error); // The failure the application layer knows, not tmux's own.
    }

    private static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(50);
        }
    }

    private static (int Exit, string Output) Tmux(params string[] arguments) => Run("tmux", arguments);

    private static (int Exit, string Output) Run(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }
}
