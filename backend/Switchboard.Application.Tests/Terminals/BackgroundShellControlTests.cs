using System.Text;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Tests.Terminals;

public sealed class BackgroundShellControlTests
{
    private const string Empty = "Done.\n────\n❯\n────\n  1 shell · ↓ to manage";
    private const string Shell = "▔▔▔▔\n  sleep 600\n  shell\n\n  Status:   running\n  Runtime:  1m\n  Command:  sleep 600\n\n  Output\n  No output yet\n\n  ← to go back · x to stop · enter/space to close · esc to close";
    private readonly FakeTerminal terminal = new();
    private readonly SessionCatalog catalog = new();

    public BackgroundShellControlTests()
    {
        catalog.Receive(new("s1", null, null, "", new SessionStarted(AgentKind.ClaudeCode, "/demo", "main")));
        catalog.Receive(new("s1", null, null, "", new BackgroundShellStarted("b1", "sleep 600")));
        catalog.Receive(new("s1", null, null, "", new AttentionRaised(AttentionKind.Finished, null)));
    }

    private BackgroundShellControl Control() => new(terminal, catalog, new TerminalInputGate());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Duplicate_commands_cannot_be_distinguished_by_the_native_dialog(bool afterSelection)
    {
        void Duplicate() => catalog.Receive(new("s1", null, null, "", new BackgroundShellStarted("b2", "sleep  600")));
        if (afterSelection) terminal.Selecting = Duplicate;
        else Duplicate();
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.DoesNotContain("x", terminal.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Secret_commands_are_verified_without_exposing_or_conflating_them(bool matches)
    {
        var command = "export GITHUB_TOKEN=ghp_" + new string('a', 36);
        catalog.Receive(new("s1", null, null, "", new BackgroundShellStarted("b1", command)));
        Assert.DoesNotContain(new string('a', 36), catalog.Snapshot().Single().BackgroundShells!.Single().Command);
        terminal.AfterSelect = Shell.Replace("sleep 600", matches ? command : command.Replace('a', 'b'));
        var error = await Control().StopAsync("t1", "b1", CancellationToken.None);
        Assert.Equal(matches, error is null);
        Assert.Equal(matches, terminal.Sent.Contains("x"));
    }

    [Fact]
    public async Task Screen_activity_arriving_after_selection_prevents_the_stop_key()
    {
        terminal.Selecting = () => catalog.Receive(new("s1", null, null, "", new ScreenRead(null, Activity: "Thinking")));
        Assert.Contains("changed state", await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Equal(["/tasks b1\r"], terminal.Sent);
    }

    [Fact]
    public async Task Stop_selects_only_the_known_shell_and_uses_its_native_stop_control()
    {
        Assert.Null(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Equal(["/tasks b1\r", "x"], terminal.Sent);
        Assert.False(terminal.AgentStopped);
        // Request acceptance is not completion: only a transcript completion removes the shell.
        Assert.Single(catalog.Snapshot().Single().BackgroundShells!);
    }

    [Theory]
    [InlineData("other", "b1")]
    [InlineData("t1", "unknown")]
    [InlineData("t1", "b1\r/exit")]
    public async Task Unknown_terminal_task_or_injected_id_sends_nothing(string id, string shell)
    {
        Assert.NotNull(await Control().StopAsync(id, shell, CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Theory]
    [InlineData("────\n❯ draft\n────")]
    [InlineData("Allow a command?\n❯ 1. Yes\n  2. No\nenter to confirm · esc to cancel")]
    [InlineData("✻ Thinking… (esc to interrupt)\n────\n❯\n────")]
    [InlineData("────\n❯\nsecond line of draft\n────")]
    [InlineData("unexpected screen")]
    public async Task Drafts_dialogs_and_busy_or_unknown_screens_are_untouched(string screen)
    {
        terminal.Shown = screen;
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Fact]
    public async Task A_different_shell_dialog_is_never_stopped()
    {
        terminal.AfterSelect = Shell.Replace("sleep 600", "npm run dev");
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.DoesNotContain("x", terminal.Sent);
    }

    [Fact]
    public async Task A_question_in_the_log_blocks_control_even_with_an_empty_screen()
    {
        catalog.Receive(new("s1", null, null, "", new AttentionRaised(AttentionKind.QuestionToSimon, "Proceed?")));
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Fact]
    public async Task A_terminal_that_ends_before_attachment_is_reported_without_input()
    {
        terminal.CannotAttach = true;
        Assert.Contains("ended", await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Fact]
    public async Task Refused_terminal_input_is_reported_without_claiming_a_stop()
    {
        terminal.RefuseInput = true;
        Assert.Contains("could not complete", await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Fact]
    public async Task Attention_arriving_after_selection_prevents_the_stop_key()
    {
        terminal.Selecting = () => catalog.Receive(new("s1", null, null, "", new AttentionRaised(AttentionKind.QuestionToSimon, "Proceed?")));
        Assert.Contains("changed state", await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Equal(["/tasks b1\r"], terminal.Sent);
    }

    [Fact]
    public async Task A_foreground_tool_is_not_interrupted()
    {
        catalog.Receive(new("s1", null, null, "", new ToolCallStarted("t2", "Bash", "dotnet test")));
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.Empty(terminal.Sent);
    }

    [Theory]
    [InlineData("running", "agent")]
    [InlineData("completed", "shell")]
    public async Task A_non_shell_or_finished_task_dialog_is_not_stopped(string status, string type)
    {
        terminal.AfterSelect = Shell.Replace("running", status).Replace("  shell\n", $"  {type}\n");
        Assert.NotNull(await Control().StopAsync("t1", "b1", CancellationToken.None));
        Assert.DoesNotContain("x", terminal.Sent);
    }

    private sealed class FakeTerminal : ITerminalHost, ITerminalScreens, ITerminalConnection
    {
        public string Shown = Empty;
        public string AfterSelect = Shell;
        public List<string> Sent { get; } = [];
        public bool AgentStopped;
        public bool CannotAttach;
        public bool RefuseInput;
        public Action? Selecting;
        public ReadOnlyMemory<byte> Screen => Encoding.UTF8.GetBytes(Shown);
        public Task<string?> ScreenAsync(string id, CancellationToken ct) => Task.FromResult<string?>(Shown);
        public Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OwnedTerminal>>([new("t1", AgentKind.ClaudeCode, "/demo", DateTimeOffset.UnixEpoch, "s1")]);
        public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken ct) => Task.FromResult<ITerminalConnection?>(CannotAttach ? null : this);
        public Task SendAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
        {
            if (RefuseInput) throw new TerminalHostException("refused input");
            var text = Encoding.UTF8.GetString(bytes.Span);
            if (text.StartsWith("/tasks", StringComparison.Ordinal)) Selecting?.Invoke();
            Sent.Add(text);
            Shown = text.StartsWith("/tasks", StringComparison.Ordinal) ? AfterSelect : Empty;
            return Task.CompletedTask;
        }
        public Task<bool> StopAsync(string id, CancellationToken ct) { AgentStopped = true; return Task.FromResult(true); }
        public Task<OwnedTerminal> StartAsync(TerminalStart s, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RecordSessionAsync(string id, string session, CancellationToken ct) => throw new NotSupportedException();
        public Task ResizeAsync(int columns, int rows, CancellationToken ct) => Task.CompletedTask;
        public IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync(CancellationToken ct) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
