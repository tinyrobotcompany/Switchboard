using System.Diagnostics;
using System.Text;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Terminals;

namespace Switchboard.Infrastructure.Tests.Terminals;

/// <summary>
/// Integration tests: a live terminal through a tmux control-mode client (ADR-0002, PRD CTL-02), against a real tmux
/// server on a throwaway socket running `sh`, never a real agent.
/// </summary>
public sealed class TmuxTerminalConnectionTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly string socket = $"switchboard-test-{Guid.NewGuid():N}";
    private readonly string project = Directory.CreateTempSubdirectory("switchboard-project-").FullName;
    private readonly TmuxTerminalHost host;

    public TmuxTerminalConnectionTests()
    {
        host = new TmuxTerminalHost(new TmuxOptions
        {
            Socket = socket,
            Commands = new Dictionary<AgentKind, IReadOnlyList<string>> { [AgentKind.ClaudeCode] = ["sh"], [AgentKind.Codex] = ["sh"] },
            NewSessionArguments = new Dictionary<AgentKind, IReadOnlyList<string>>(), // sh takes no session id.
        });
    }

    public void Dispose()
    {
        Run("tmux", "-L", socket, "kill-server");
        var uid = Run("id", "-u").Trim();
        File.Delete(Path.Combine(Environment.GetEnvironmentVariable("TMUX_TMPDIR") ?? "/tmp", $"tmux-{uid}", socket));
        Directory.Delete(project, recursive: true);
    }

    private Task<OwnedTerminal> StartShellAsync(int columns = 80, int rows = 24) =>
        host.StartAsync(new TerminalStart(AgentKind.ClaudeCode, project, columns, rows), CancellationToken.None);

    [Fact]
    public async Task Typed_keys_reach_the_shell_and_its_output_comes_back()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);

        await terminal.SendAsync("echo hi\r"u8.ToArray(), CancellationToken.None);

        await output.WaitForAsync("hi\r\n");
    }

    [Fact]
    public async Task The_screen_on_attach_shows_what_was_already_there_with_the_cursor_in_place()
    {
        var shell = await StartShellAsync();
        await using (var first = (await host.AttachAsync(shell.Id, CancellationToken.None))!)
        {
            var output = new OutputReader(first);
            await first.SendAsync("echo before\r"u8.ToArray(), CancellationToken.None);
            await output.WaitForAsync("before\r\n");
        }

        await using var second = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        var screen = Encoding.UTF8.GetString(second.Screen.Span);
        Assert.StartsWith("\u001b[H\u001b[2J", screen, StringComparison.Ordinal); // Drawn on a cleared terminal.
        Assert.Contains("echo before\r\nbefore\r\n", screen, StringComparison.Ordinal);
        Assert.Matches(@"\u001b\[3;\d+H$", screen); // Cursor on the third row, after the prompt.
    }

    // Simon, 2026-12-11: after the page was reloaded, a dropped image's path reached Claude Code as typed keys instead of
    // a paste, so it was not attached. The agent had turned on bracketed paste before the page opened the terminal, and
    // the screen on attach did not say so, so the page pasted without the brackets.
    [Fact]
    public async Task The_screen_on_attach_carries_that_the_agent_takes_pastes_in_brackets()
    {
        const string command = "printf '\\033[?2004h'; echo ready\r";
        const string mode = "\u001b[?2004h";
        var shell = await StartShellAsync();
        await using (var first = (await host.AttachAsync(shell.Id, CancellationToken.None))!)
        {
            var output = new OutputReader(first);
            await first.SendAsync(Encoding.UTF8.GetBytes(command), CancellationToken.None);
            await output.WaitForAsync("ready\r\n");
        }

        await using var second = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        Assert.Contains(mode, Encoding.UTF8.GetString(second.Screen.Span), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Text_beyond_ASCII_and_a_long_paste_arrive_intact()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);
        var word = "héllo-✓-" + new string('x', 3000);

        await terminal.SendAsync(Encoding.UTF8.GetBytes($"echo {word} | wc -c\r"), CancellationToken.None);

        await output.WaitForAsync($"{Encoding.UTF8.GetByteCount(word) + 1}\r\n");
    }

    [Fact]
    public async Task Resizing_changes_the_terminal_size()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        await terminal.ResizeAsync(132, 43, CancellationToken.None);

        Assert.Equal("132x43", await Eventually(
            () => Run("tmux", "-L", socket, "display-message", "-p", "-t", $"={shell.Id}:", "#{window_width}x#{window_height}").Trim(),
            size => size == "132x43"));
    }

    [Theory]
    [InlineData(0, 24)]
    [InlineData(80, 1001)]
    public async Task A_size_outside_1_to_1000_is_refused(int columns, int rows)
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => terminal.ResizeAsync(columns, rows, CancellationToken.None));
    }

    [Fact]
    public async Task Output_ends_when_the_session_is_stopped()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);

        await host.StopAsync(shell.Id, CancellationToken.None);

        await output.Completion.WaitAsync(Patience);
    }

    [Fact]
    public async Task Typing_or_resizing_after_the_terminal_ended_fails_instead_of_being_lost()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);
        await host.StopAsync(shell.Id, CancellationToken.None);
        await output.Completion.WaitAsync(Patience);

        await Assert.ThrowsAsync<TmuxException>(() => terminal.SendAsync("lost\r"u8.ToArray(), CancellationToken.None).WaitAsync(Patience));
        await Assert.ThrowsAsync<TmuxException>(() => terminal.ResizeAsync(100, 30, CancellationToken.None).WaitAsync(Patience));
    }

    [Fact]
    public async Task Typing_completes_only_once_tmux_has_accepted_the_keys()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        await terminal.SendAsync("x"u8.ToArray(), CancellationToken.None);

        // Accepted means typed: the key is already on the screen line, with no waiting.
        Assert.Contains("x", Run("tmux", "-L", socket, "capture-pane", "-p", "-t", $"={shell.Id}:"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closing_the_terminal_view_leaves_the_agent_running()
    {
        var shell = await StartShellAsync();
        var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;

        await terminal.DisposeAsync();

        Assert.Equal([shell], await host.ListAsync(CancellationToken.None));
        Assert.Equal("0", Run("tmux", "-L", socket, "display-message", "-p", "-t", $"={shell.Id}:", "#{session_attached}").Trim());
    }

    [Fact]
    public async Task Closing_a_view_whose_output_nobody_reads_does_not_hang()
    {
        var shell = await StartShellAsync();
        var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        await terminal.SendAsync("seq 1 300000\r"u8.ToArray(), CancellationToken.None); // Far more output than is buffered.
        await Task.Delay(1000);

        await terminal.DisposeAsync().AsTask().WaitAsync(Patience);
    }

    [Fact]
    public async Task A_session_that_ends_while_it_is_being_attached_is_not_found()
    {
        // A stand-in tmux ends the session just before the control client attaches.
        var shell = await StartShellAsync();
        var wrapper = Path.Combine(project, "tmux-racing-an-attach");
        File.WriteAllText(wrapper, "#!/bin/sh\nfor a in \"$@\"; do [ \"$a\" = -C ] && tmux -L \"$2\" kill-session -t \"=" + shell.Id + "\"; done\nexec tmux \"$@\"\n");
        Run("chmod", "u+x", wrapper);
        var racing = new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });

        Assert.Null(await racing.AttachAsync(shell.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Only_output_after_both_the_screen_and_the_cursor_replies_is_forwarded()
    {
        // A scripted control client: output between the two snapshot replies predates the cursor, so it is not
        // forwarded again; output after both is.
        var shell = await StartShellAsync();
        var scripted = ScriptedTmux(
            "%begin 1 1 1", "screen line", "%end 1 1 1",
            "%output %0 BETWEEN",
            "%begin 1 2 1", "3 0 1", "%end 1 2 1",
            "%output %0 AFTER");

        await using var terminal = (await scripted.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);

        await output.WaitForAsync("AFTER");
        Assert.Equal("AFTER", output.Text);
        Assert.EndsWith("screen line\u001b[?2004h\u001b[0m\u001b[1;4H", Encoding.UTF8.GetString(terminal.Screen.Span), StringComparison.Ordinal);
    }

    // tmux 3.5 and later say whether the agent takes pastes in brackets; tmux 3.4 (Ubuntu 24.04, the oldest Switchboard
    // supports) answers nothing for that flag. Both agents Switchboard runs always take pastes in brackets, so an
    // unknown answer means yes.
    [Theory]
    [InlineData("3 0 1", "\u001b[?2004h")]
    [InlineData("3 0 0", "\u001b[?2004l")]
    [InlineData("3 0 ", "\u001b[?2004h")]
    public async Task Without_an_answer_from_tmux_the_agent_is_taken_to_take_pastes_in_brackets(string reply, string mode)
    {
        var shell = await StartShellAsync();
        var scripted = ScriptedTmux("%begin 1 1 1", "screen line", "%end 1 1 1", "%begin 1 2 1", reply, "%end 1 2 1");

        await using var terminal = (await scripted.AttachAsync(shell.Id, CancellationToken.None))!;

        Assert.EndsWith($"screen line{mode}\u001b[0m\u001b[1;4H", Encoding.UTF8.GetString(terminal.Screen.Span), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_attach_cancelled_while_tmux_has_not_replied_ends_its_client()
    {
        var shell = await StartShellAsync();
        var silent = ScriptedTmux(); // Never replies.
        var pidFile = Path.Combine(project, "client.pid");
        using var cancel = new CancellationTokenSource();

        var attaching = silent.AttachAsync(shell.Id, cancel.Token);
        await Eventually(() => File.Exists(pidFile) && File.ReadAllText(pidFile).Trim().Length > 0, started => started);
        await cancel.CancelAsync(); // The client is running and its reply is awaited.

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attaching.WaitAsync(Patience));
        var pid = File.ReadAllText(pidFile).Trim();
        Assert.True(await Eventually(() => Run("sh", "-c", $"kill -0 {pid} 2>/dev/null && echo alive || echo gone").Trim(), s => s == "gone") == "gone");
    }

    /// <summary>
    /// A stand-in tmux: ordinary calls go to the real tmux, but the control client prints these lines and then waits,
    /// as a client whose tmux is slow or stuck would. It records its process id in client.pid.
    /// </summary>
    private TmuxTerminalHost ScriptedTmux(params string[] lines)
    {
        var transcript = Path.Combine(project, "transcript");
        File.WriteAllLines(transcript, lines);
        var wrapper = Path.Combine(project, "tmux-scripted");
        File.WriteAllText(wrapper,
            "#!/bin/sh\nfor a in \"$@\"; do if [ \"$a\" = -C ]; then echo $$ > '" + Path.Combine(project, "client.pid")
            + "'; read -r command; cat '" + transcript + "'; exec sleep 30; fi; done\nexec tmux \"$@\"\n");
        // It answers only once the connection has sent its first command, as tmux does, so no reply comes before
        // the command it answers.
        Run("chmod", "u+x", wrapper);
        return new TmuxTerminalHost(new TmuxOptions { Socket = socket, Executable = wrapper });
    }

    [Theory]
    [InlineData("not-a-session")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Only_a_session_Switchboard_started_can_be_attached(string id)
    {
        await StartShellAsync();

        Assert.Null(await host.AttachAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task A_session_made_by_hand_on_the_socket_cannot_be_attached()
    {
        await StartShellAsync(); // Switchboard's server, so the by-hand session lives on it.
        Run("tmux", "-L", socket, "new-session", "-d", "-s", "11111111-1111-1111-1111-111111111111", "--", "sh");

        Assert.Null(await host.AttachAsync("11111111-1111-1111-1111-111111111111", CancellationToken.None));
    }

    [Fact]
    public async Task A_keystroke_comes_back_within_100_ms_at_the_95th_percentile()
    {
        var shell = await StartShellAsync();
        await using var terminal = (await host.AttachAsync(shell.Id, CancellationToken.None))!;
        var output = new OutputReader(terminal);
        await terminal.SendAsync("cat\r"u8.ToArray(), CancellationToken.None); // cat echoes every key through the terminal.
        await output.WaitForAsync("cat\r\n");

        var timings = new List<TimeSpan>();
        for (var i = 0; i < 40; i++)
        {
            var key = (char)('a' + (i % 26));
            var seen = output.Text.Length;
            var clock = Stopwatch.StartNew();
            await terminal.SendAsync(new[] { (byte)key }, CancellationToken.None);
            await output.WaitForAsync(key.ToString(), after: seen);
            timings.Add(clock.Elapsed);
        }

        var p95 = timings.Order().ElementAt((int)Math.Ceiling(timings.Count * 0.95) - 1);
        Assert.True(p95 < TimeSpan.FromMilliseconds(100), $"p95 keystroke round trip was {p95.TotalMilliseconds:F1} ms");
    }

    private static async Task<T> Eventually<T>(Func<T> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            var value = read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(50);
        }
    }

    private static string Run(string executable, params string[] arguments)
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
        return output;
    }

    /// <summary>Collects a terminal's output in the background, so tests can wait for text in it.</summary>
    private sealed class OutputReader
    {
        private readonly StringBuilder text = new();
        private readonly SemaphoreSlim changed = new(0);

        public OutputReader(ITerminalConnection terminal) => Completion = ReadAsync(terminal);

        public Task Completion { get; }

        public string Text
        {
            get
            {
                lock (text)
                {
                    return text.ToString();
                }
            }
        }

        public async Task WaitForAsync(string expected, int after = 0)
        {
            var deadline = DateTime.UtcNow + Patience;
            while (Text.IndexOf(expected, after, StringComparison.Ordinal) < 0)
            {
                var left = deadline - DateTime.UtcNow;
                Assert.True(left > TimeSpan.Zero, $"Did not see {expected.Replace("\r", "\\r").Replace("\n", "\\n")} in: {Text}");
                await changed.WaitAsync(left);
            }
        }

        private async Task ReadAsync(ITerminalConnection terminal)
        {
            var decoder = Encoding.UTF8.GetDecoder();
            await foreach (var chunk in terminal.ReadOutputAsync(CancellationToken.None))
            {
                var chars = new char[decoder.GetCharCount(chunk.Span, flush: false)];
                decoder.GetChars(chunk.Span, chars, flush: false);
                lock (text)
                {
                    text.Append(chars);
                }

                changed.Release();
            }

            changed.Release();
        }
    }
}
