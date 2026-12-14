# 0008. What an agent is doing right now is read from its screen

## Status

Accepted (on merge of the pull request that adds this record). Adds to ADR-0003; ADR-0005 is unchanged.

## Context

ADR-0003 observes agents through their session logs. On 2026-12-10 Simon found two things the logs cannot show:

- Codex logs no approval prompt. Switchboard inferred a command approval from the command itself, but an approval
  for a connected-app tool ("Allow GitHub to create a pull request?", called inside Codex's `exec` tool) was never
  shown as Needs you, while a command approval a moment later was. To Simon this looked inconsistent.
- Claude Code ended its turn while a workflow it started kept running ("✻ Waiting for 1 dynamic workflow to
  finish"). The log said the turn had finished, so the agent was listed as Your turn while it was still working.

Both agents always show these states on screen, in the terminal Switchboard runs them in (ADR-0002).

## Decision

For the agents Switchboard runs, it reads each terminal's visible screen every half second (`tmux capture-pane -p -J`,
read-only) and applies one rule to Claude Code and Codex alike:

| The bottom of the screen shows | The agent is |
|---|---|
| An approval dialog: a question, then numbered choices whose first one agrees ("Yes…", "Allow…"), one of them selected, and below them at most the dialog's hint (one or more lines of "<key> to <action>") | **Needs you**, with that question |
| Claude Code's question to Simon (AskUserQuestion): under a border, its tab bar ("Ask · …"), the question and numbered answers, then its hint, and below that at most the input box with Simon's message | **Needs you**, "Question for you", with that question |
| A working line just above the input box ("… esc to interrupt", "Waiting for … to finish", a spinner "…ing…"), past any notice drawn on the right ("✔ Update installed") | **Working**, with that line, without its timer |
| Neither | as its log says (finished: **Your turn**, then **Idle** after 10 minutes) |

- Only a change is passed on, as a `screenRead` event with no timestamp: reading a screen is not the agent's activity.
- What the log says the session waits for (a workflow launch prompt, a question) comes before an approval read from
  the screen.
- Only the question and the working line leave the screen reader; no other screen text is kept or logged (PRD SEC-05).
- Switchboard still answers nothing (ADR-0005): approvals are answered in the terminal.
- Claude Code writes no log line for its question until it is answered (2.1.341, 2026-12-11), so only the screen shows
  it waiting. The question is read by its frame, not its answers: they change as Simon types one of his own. Where a
  log does hold the question first, it is a question for Simon too, until its answer arrives.

## Alternatives considered

- **Infer every approval from the logs:** treat connected-app calls that are not reads as waiting. Rejected by Simon:
  it is a guess, and the next kind of approval would be missed again.
- **Hooks or notifications from the agents:** Codex has none for its approvals, and they would not show background
  work either.

Background shells are tracked independently of the foreground turn and controlled as described in [ADR-0013](0013-background-shells-and-individual-stop.md). A shell alone does not mean the agent is working.

## Consequences

- Positive: one rule for both agents, based on what Simon himself sees; new kinds of approval are caught as long as
  they look like approval dialogs.
- Negative: agents running outside Switchboard are still known only from their logs (they are not in the sidebar).
- Risks: a change in how Claude Code or Codex draw their screens. Mitigated by tests taken from their real screens,
  and the log rules still apply when the screen shows nothing.

## Validation

`AgentScreenTests` (approval and working screens from both agents, and screens that are neither), `ScreenApprovalsTests`,
`ScreenPromptTests`, `ScreenApprovalServiceTests` and a real-tmux `TmuxTerminalHostTests` case.
