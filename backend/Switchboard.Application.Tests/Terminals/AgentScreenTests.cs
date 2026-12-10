using Switchboard.Application.Terminals;

namespace Switchboard.Application.Tests.Terminals;

/// <summary>
/// An approval is read from what the agent's terminal shows (Simon, 2026-12-10; ADR-0008): Codex logs no prompt, and
/// a GitHub app approval was missed while a command approval was caught.
/// </summary>
public sealed class AgentScreenTests
{
    // Simon's screenshot of 2026-12-10: Codex asking to call the GitHub app, which Switchboard missed.
    private const string CodexAppApproval = """
        • Added .worktrees/complete-plugin-bundles/scripts/tests/published-skill-content.test.mjs (+32 -0)
            1 +import assert from 'node:assert/strict';
          ▸ 2 tool calls · Calling codex_apps.github.create_pull_request

          Field 1/1
          Allow GitHub to create a pull request?

          Title: fix: block publication on every Codex finding
          base: main
          body: The existing review check passed Medium and Low findings,...

          › 1. Allow                  Run the tool and continue
            2. Allow for this session Run the tool and remember this choice for this session
            3. Always allow           Run the tool and remember this choice for future tool calls
            4. Cancel                 Cancel this tool call
          enter to submit | esc to cancel
        """;

    // Simon's screenshot of 2026-12-10: Codex asking to run a command outside its sandbox, its reason wrapped.
    private const string CodexCommandApproval = """
        • Edited 2 files (+8 -0)

          Would you like to run the following command?

          Environment: local

          Reason: May I scan, test, commit and push the source corrections for every publication finding
          and the final bundle additions?

          $ git add . && git commit -m 'fix: resolve publication findings' && git push origin feature/complete-plugin-bundles

        › 1. Yes, proceed (y)
          2. Yes, and don't ask again for commands that start with `git add .` (p)
          3. No, and tell Codex what to do differently (esc)

          Press enter to confirm or esc to cancel
        """;

    private const string ClaudeCodePermission = """
        ╭──────────────────────────────────────────────────────────────────────────────╮
        │ Bash command                                                                 │
        │                                                                              │
        │   git push origin fix/idle-after-ten-minutes                                 │
        │   Push the branch                                                            │
        │                                                                              │
        │ Do you want to proceed?                                                      │
        │ ❯ 1. Yes                                                                     │
        │   2. Yes, and don't ask again for git push commands in /Users/example/app    │
        │   3. No, and tell Claude what to do differently (esc)                        │
        ╰──────────────────────────────────────────────────────────────────────────────╯
        """;

    [Theory]
    [InlineData(CodexAppApproval, "Allow GitHub to create a pull request?")]
    [InlineData(CodexCommandApproval, "May I scan, test, commit and push the source corrections for every publication finding and the final bundle additions?")]
    [InlineData(ClaudeCodePermission, "Do you want to proceed?")]
    public void An_approval_dialog_on_screen_is_the_question_it_asks(string screen, string question)
    {
        Assert.Equal(question, AgentScreen.Question(screen));
    }

    [Fact]
    public void The_choice_moved_down_with_the_arrow_keys_is_still_an_approval()
    {
        var moved = CodexAppApproval.Replace("› 1. Allow", "  1. Allow").Replace("  2. Allow for this session", "› 2. Allow for this session");

        Assert.Equal("Allow GitHub to create a pull request?", AgentScreen.Question(moved));
    }

    [Theory]
    [InlineData("")]
    // Codex at work: Simon's own messages start with the same mark as a selected choice.
    [InlineData("""
        › WHY IS THIS TAKING SO LONG?
          ▸ Ran git add .github/scripts/codex-pr-review.mjs

        • I can finish it. Do you want me to continue?
        """)]
    // A reply that lists numbered options is not a dialog: no choice is selected.
    [InlineData("""
        Which do you prefer?
          1. Yes, merge it now
          2. No, wait for the review
        """)]
    // A dialog that was answered and scrolled up: the agent has written more below it.
    [InlineData("""
        Do you want to proceed?
        ❯ 1. Yes
          2. No
        ● Bash(git push)
          ⎿  Everything up-to-date
        ✻ Working… (3s · esc to interrupt)
        """)]
    public void Anything_else_on_screen_is_no_approval(string screen)
    {
        Assert.Null(AgentScreen.Question(screen));
    }

    // The agents' live screens, 2026-12-10: what each shows just above its input box while it works.
    [Theory]
    [InlineData("""
          ⎿  1 skill available
        ● The pilot test, which checks 3 skills, is running. You don't need to do anything.

        ✻ Waiting for 1 dynamic workflow to finish
        ──────────────────────────────────────────────
        ❯
        ──────────────────────────────────────────────
          ⏵⏵ auto mode on (shift+tab to cycle)
          ◯ skill-audit  ▰▰▰▰▰▰▱▱  4/5 · 1h58m · ↓ 371.4k tokens
        """, "Waiting for 1 dynamic workflow to finish")]
    [InlineData("""
        ● Bash(sh scripts/test.sh)
          ⎿  Running…

        ✶ Pondering… (2m 3s · ↓ 4.1k tokens · esc to interrupt)
        ──────────────────────────────────────────────
        ❯
        ──────────────────────────────────────────────
        """, "Pondering…")]
    [InlineData("""
            ▸ Ran git status --short --branch && git fetch origin --prune
        • Working (4m 35s • esc to interrupt)
          └ Tip: Press ⌥. to increase reasoning effort or ⌥, to decrease it.
        › Ask Codex to do anything
          GPT-6-Astra medium · ~/Projects/Applications/skills · Fix medium findings
          ← for agents · ? for shortcuts
        """, "Working")]
    public void An_agent_at_work_says_so_just_above_its_input_box(string screen, string activity)
    {
        Assert.Equal(activity, AgentScreen.Activity(screen));
    }

    [Theory]
    [InlineData("""
          Worked for 14s • 10:03
        ──────────────────────────────────────────────
        › Ask Codex to do anything
        ──────────────────────────────────────────────
          GPT-6-Astra medium · ~/Projects/Applications/skills-validation · Restart session
        """)]
    [InlineData("""
        ● Done: the branch is pushed.
        ✻ Worked for 41s
        ──────────────────────────────────────────────
        ❯
        ──────────────────────────────────────────────
          ⏵⏵ auto mode on (shift+tab to cycle)
        """)]
    // Codex finished: its last reply begins with the same word as its working line.
    [InlineData("""
          • Working tree is clean; local main matches origin/main at 17205a8.
        ──────────────────────────────────────────────
        › Ask Codex to do anything
        """)]
    public void An_agent_waiting_for_its_next_message_shows_no_activity(string screen)
    {
        Assert.Null(AgentScreen.Activity(screen));
    }
}
