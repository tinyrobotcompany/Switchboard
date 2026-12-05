using System.Text;
using Switchboard.Infrastructure.Terminals;

namespace Switchboard.Infrastructure.Tests.Terminals;

/// <summary>Unit tests on control-mode lines recorded from tmux 3.8 (ADR-0002: careful parser, recorded transcripts).</summary>
public sealed class ControlModeParserTests
{
    private readonly ControlModeParser parser = new();

    private ControlModeEvent? Parse(string line) => parser.ParseLine(Encoding.UTF8.GetBytes(line));

    [Fact]
    public void Output_is_unescaped_to_the_exact_bytes_the_pane_wrote()
    {
        var output = Assert.IsType<ControlModeEvent.Output>(Parse(@"%output %0  hé\015\012hé\015\012sh-3.2$ "));

        Assert.Equal(Encoding.UTF8.GetBytes(" hé\r\nhé\r\nsh-3.2$ "), output.Data);
    }

    [Fact]
    public void Escape_sequences_and_backslashes_come_through_as_bytes()
    {
        var output = Assert.IsType<ControlModeEvent.Output>(Parse(@"%output %12 \015\033[Kpath\134file"));

        Assert.Equal(Encoding.UTF8.GetBytes("\r\u001b[Kpath\\file"), output.Data);
    }

    [Fact]
    public void A_reply_to_one_of_our_commands_carries_its_lines()
    {
        Assert.Null(Parse("%begin 1796480017 319 1"));
        Assert.Null(Parse("first line \u001b[31mred"));
        Assert.Null(Parse("second line"));

        var reply = Assert.IsType<ControlModeEvent.Reply>(Parse("%end 1796480017 319 1"));

        Assert.False(reply.Failed);
        Assert.Equal(["first line \u001b[31mred", "second line"], reply.Lines.Select(line => Encoding.UTF8.GetString(line)));
    }

    [Fact]
    public void A_failed_command_is_a_failed_reply()
    {
        Parse("%begin 1796480017 320 1");
        Parse("can't find pane: =nope:");

        Assert.True(Assert.IsType<ControlModeEvent.Reply>(Parse("%error 1796480017 320 1")).Failed);
    }

    [Fact]
    public void The_reply_to_attaching_itself_is_not_a_reply_to_our_commands()
    {
        // Flag 0: tmux ran the command for the attach, not for a command this client sent.
        Assert.Null(Parse("%begin 1796480016 315 0"));
        Assert.Null(Parse("%end 1796480016 315 0"));
    }

    [Fact]
    public void A_line_inside_a_reply_that_looks_like_a_notification_is_still_reply_text()
    {
        Parse("%begin 1796480017 321 1");
        Parse("%output %0 typed by the user");

        var reply = Assert.IsType<ControlModeEvent.Reply>(Parse("%end 1796480017 321 1"));

        Assert.Equal("%output %0 typed by the user", Encoding.UTF8.GetString(Assert.Single(reply.Lines)));
    }

    [Theory]
    [InlineData("%end 1796480017 999 1")]
    [InlineData("%error 1796480017 999 1")]
    [InlineData("%end of the screen line")]
    public void A_reply_line_that_looks_like_an_end_but_does_not_match_its_begin_is_reply_text(string line)
    {
        // For example screen text captured from an agent, or another reply's terminator.
        Parse("%begin 1796480017 322 1");
        Assert.Null(Parse(line));

        var reply = Assert.IsType<ControlModeEvent.Reply>(Parse("%end 1796480017 322 1"));

        Assert.Equal(line, Encoding.UTF8.GetString(Assert.Single(reply.Lines)));
    }

    [Fact]
    public void Exit_ends_the_connection()
    {
        Assert.IsType<ControlModeEvent.Exited>(Parse("%exit"));
        Assert.IsType<ControlModeEvent.Exited>(Parse("%exit detached"));
    }

    [Theory]
    [InlineData("%session-changed $0 t")]
    [InlineData("%window-renamed @0 bash")]
    [InlineData("%layout-change @0 a87d,100x30,0,0,0 a87d,100x30,0,0,0 *")]
    [InlineData("%output")] // Malformed: no pane and no data.
    [InlineData("")]
    public void Other_notifications_are_ignored(string line)
    {
        Assert.Null(Parse(line));
    }

    [Fact]
    public void A_backslash_not_followed_by_three_octal_digits_is_kept_as_it_is()
    {
        var output = Assert.IsType<ControlModeEvent.Output>(Parse(@"%output %0 a\9b\"));

        Assert.Equal(Encoding.UTF8.GetBytes(@"a\9b\"), output.Data);
    }
}
