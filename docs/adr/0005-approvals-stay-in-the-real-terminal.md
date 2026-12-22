# 0005. Approvals stay in the real terminal

## Status

Accepted (on merge of the pull request that adds this record). Partly superseded on 2026-12-22 by
[ADR-0017](0017-factory-agent-in-chief.md): an Agent in Chief that the coding factory started, after Simon
approved its plan in Switchboard, launches its approved workflows without a launch prompt. Everything
else here still applies, including to that session's own tool-permission prompts.

## Context

Simon's rules (`~/.claude/CLAUDE.md`, "How Claude runs multi-agent work") require that he approves
every workflow launch in **Claude Code's own launch prompt**. He must never choose "Yes, and don't ask
again", and nothing may pre-approve merges, deployments, workflow runs or similar actions. A dashboard
that answers prompts with one click could quietly weaken that control. The browser terminal (ADR-0002)
shows the real prompt, so answering there is the same act as answering in a normal terminal.

## Decision

- Every prompt can be answered in the **embedded real terminal**. It shows exactly what Claude Code or
  Codex renders, including "View raw script".
- **Workflow launch prompts:** no button, no shortcut and no auto-answer. The card shows "Launch
  prompt waiting" and a "Go to terminal" action that opens and focuses the terminal.
- **"Don't ask again" options** are never offered outside the terminal.
- **Ordinary tool-permission prompts** may have quick-reply buttons (for example "Allow once" or
  "Deny"), only when:
  - the card shows the full prompt text;
  - the keystroke sent is exactly the terminal's keystroke for that choice;
  - the session is Switchboard-owned.
- Switchboard **never answers anything automatically.** There are no rules, no "always allow" and no
  batching.
- A Codex AiC's pending assignment approvals are surfaced as "Approval waiting" with "Go to terminal",
  like launch prompts.

## Alternatives considered

- **Answer everything from cards:** most convenient, but breaks Simon's approval model. Rejected.
- **No quick replies at all:** safest, but every routine permission becomes several clicks. Rejected,
  in favour of the bounded quick replies above.
- **Do nothing (terminal only):** acceptable, but slower for routine prompts.

## Consequences

- Positive: Simon's approval model holds unchanged in the browser.
- Negative: launch prompts always need the terminal view.
- Risks: misclassifying a launch prompt as an ordinary permission prompt. Mitigated by defaulting to
  "Go to terminal" whenever the classifier is unsure, and by fixture tests for each prompt kind.

## Implementation plan

SWB-071 (attention detection and classification), SWB-074 (quick replies with the ADR-0005 limits).

## Validation

- Fixture tests show a launch prompt never produces a quick-reply action.
- Unknown prompts produce "Go to terminal" only.

## Review trigger

Any change to Simon's approval rules in `custom-skills`.
