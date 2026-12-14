using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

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

    // Simon's screenshot of 2026-12-11 10:46: Claude Code asking to launch a workflow. Its hint now takes two lines, and
    // the second one ("ctrl+g to edit script…") hid the dialog: the agent was listed as Working instead of Needs you.
    private const string ClaudeCodeWorkflowLaunch = """
        ● Workflow(Tempo Part A: port our own Python scripts/tests to Node or shell and delete them; 3 coding agents + 3 adversarial
                 checkers; no pushes)
        ──────────────────────────────────────────────────────────────────────────────
         Run a dynamic workflow?

           Tempo Part A: port our own Python scripts/tests to Node or shell and delete them; 3 coding agents + 3 adversarial checkers; no
           pushes

          Phases:
           1. Port — 3 coding agents, own branch + worktree each, commit only
              · "${…}nnYour task:n${…}"  · "${…}nnCoding agent's report:n${…}"
           2. Check — 1 adversarial read-only checker per branch

          Dynamic workflows can use a lot of tokens quickly by running many subagents in parallel — which counts against your usage limit.
          Stop a running workflow at any time with /workflows, or disable dynamic workflows in /config.

          ❯ 1. Yes, run it
            2. View raw script
            3. No

          Esc to cancel · Tab to amend · ctrl+x r to report unwanted prompt
          ctrl+g to edit script in $EDITOR
        """;

    // The live screen of Claude Code 2.1.341 asking a question (AskUserQuestion), 2026-12-11. Its log holds no line for
    // the question until it is answered, so the screen is the only sign that it waits for Simon.
    private const string ClaudeCodeQuestion = """
        ❯ Use the AskUserQuestion tool once to ask me "Which colour do you prefer?" with the options Red and Blue. Do nothing else.

        ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
          Ask · Colour

          Which colour do you prefer?
          ❯ 1. Red
               Choose red.
            2. Blue
               Choose blue.
            3. Type something else

          ↑/↓ to navigate · enter to select · esc to cancel
        """;

    // Simon's screenshot of 2026-12-11 10:57: while he typed a reply, the question lost its selection mark, and the input
    // box with his text came below it. Claude Code still waited for his answer; the agent was listed as Working.
    private const string ClaudeCodeQuestionWhileSimonTypes = """
        ● PR 4a is committed locally on top of PR 3, and its hook passed. PR 4b hits a storage problem. · summary
        ──────────────────────────────────────────────────────────────────────────────
         Ask  apt hosting   Versions   Submit

          Each Switchboard release adds ~86 MB of .deb files to the apt repository, and git keeps every file ever committed, so
          tinyrobotcompany/apt would grow by ~86 MB per release. How should it be published?
          1. Replace history (Recommended)
             Each release, the bot replaces tinyrobotcompany/apt's main branch with a single fresh commit holding only the current files.
          2. Build it in the apt repo
             A workflow in tinyrobotcompany/apt downloads the .deb files from Switchboard's GitHub Releases.
          3. Type something else


          Send or clear your message to answer · ctrl+s to stash
        ──────────────────────────────────────────────────────────────────────────────
        ❯ This is really, really, really bad ->
          file:///Users/example/Pictures/screenshot.png /// Claude was waiting for a question it had asked
        ──────────────────────────────────────────────────────────────────────────────
          ⏵⏵ auto mode on (shift+tab to cycle) · PR #141
        """;

    // The same question once Simon types an answer of his own: it takes the place of "Type something else" (2026-12-11).
    private const string ClaudeCodeQuestionWithTypedAnswer = """
        ❯ Use the AskUserQuestion tool once to ask me "Which colour do you prefer?" with the options Red and Blue. Do nothing else.

        ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
          Ask · Colour

          Which colour do you prefer?
            1. Red
               Choose red.
            2. Blue
               Choose blue.
          ❯ 3. hmm, let me think

          ↑/↓ to navigate · enter to submit · ctrl+g to edit in VS Code · esc to cancel
        """;

    [Theory]
    [InlineData(ClaudeCodeQuestion)]
    [InlineData(ClaudeCodeQuestionWithTypedAnswer)]
    public void A_question_to_Simon_on_screen_is_a_question_not_an_approval(string screen)
    {
        Assert.Equal(new ScreenDialog("Which colour do you prefer?", AttentionKind.QuestionToSimon), AgentScreen.Dialog(screen));
    }

    [Fact]
    public void A_question_the_agent_wrote_more_after_was_answered()
    {
        var answered = ClaudeCodeQuestion + "\n● You chose Red.\n";

        Assert.Null(AgentScreen.Dialog(answered));
    }

    [Fact]
    public void A_question_Simon_is_typing_an_answer_to_still_waits_for_him()
    {
        Assert.Equal(
            new ScreenDialog("Each Switchboard release adds ~86 MB of .deb files to the apt repository, and git keeps every file ever committed, so tinyrobotcompany/apt would grow by ~86 MB per release. How should it be published?", AttentionKind.QuestionToSimon),
            AgentScreen.Dialog(ClaudeCodeQuestionWhileSimonTypes));
    }

    [Theory]
    [InlineData(CodexAppApproval)]
    [InlineData(CodexCommandApproval)]
    [InlineData(ClaudeCodePermission)]
    public void A_dialog_whose_first_choice_agrees_is_a_permission_prompt(string screen)
    {
        Assert.Equal(AttentionKind.PermissionPrompt, AgentScreen.Dialog(screen)?.Kind);
    }

    [Fact]
    public void A_workflow_launch_prompt_is_never_an_ordinary_permission()
    {
        Assert.Equal(new ScreenDialog("Run a dynamic workflow?", AttentionKind.WorkflowLaunchPrompt), AgentScreen.Dialog(ClaudeCodeWorkflowLaunch));
    }

    // Claude Code 2.1.341 shows "Large workflow · /workflows to stop" when a run grows past the size guideline (its
    // binary, 2026-12-14); Simon's rules say to pause the run and ask him. Its exact place on screen is not yet seen live.
    private const string ClaudeCodeLargeWorkflow = """
        ● Workflow(Audit every skill)
          ⎿  Running in the background

        ✻ Waiting for 1 dynamic workflow to finish

        ────────────────────────────────────────────────────────────────────────
        ❯
        ────────────────────────────────────────────────────────────────────────
          ⏵⏵ auto mode on                          ⚠ Large workflow · /workflows to stop
        """;

    [Fact]
    public void The_large_workflow_notice_is_a_large_workflow_warning()
    {
        Assert.Equal(new ScreenDialog("Large workflow · /workflows to stop", AttentionKind.LargeWorkflowWarning), AgentScreen.Dialog(ClaudeCodeLargeWorkflow));
    }

    [Fact]
    public void Large_workflow_written_in_the_conversation_is_not_the_notice()
    {
        var said = "● Tell Simon if a Large workflow · /workflows to stop notice appears.\n\n" + ClaudeCodeLargeWorkflow.Replace("⚠ Large workflow · /workflows to stop", "", StringComparison.Ordinal);

        Assert.Null(AgentScreen.Dialog(said));
    }

    [Fact]
    public void A_workflow_launch_prompt_whose_hint_takes_two_lines_is_still_an_approval()
    {
        Assert.Equal("Run a dynamic workflow?", AgentScreen.Question(ClaudeCodeWorkflowLaunch));
    }

    [Fact]
    public void Text_below_the_choices_that_is_not_a_key_hint_still_means_the_dialog_was_answered()
    {
        var answered = ClaudeCodeWorkflowLaunch + "\n● Running the workflow in the background.\n";

        Assert.Null(AgentScreen.Question(answered));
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
    // Simon's screenshot of 2026-12-11 10:49: a notice drawn on the right, between the working line and the input box,
    // hid the working line: the agent was listed as Your turn while its workflow ran.
    [InlineData("""
        ● Part A is running: 3 agents are porting the Python scripts and tests in parallel, with 3 checkers to follow.

        ✻ Waiting for 1 dynamic workflow to finish
                                                                               ✔ Update installed · restart to apply
        ──────────────────────────────────────────────
        ❯
        ──────────────────────────────────────────────
          ⏵⏵ auto mode on (shift+tab to cycle)
          ◯ tempo-remove-python-tooling  ▱▱▱▱▱▱▱▱  0/3 · 50s · ↓ 235.9k tokens
        """, "Waiting for 1 dynamic workflow to finish")]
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
