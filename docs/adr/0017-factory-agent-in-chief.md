# 0017. The factory starts an Agent in Chief, which runs its own workflows

## Status

Accepted (on merge of the pull request that adds this record). Decided by Simon on 2026-12-22.
Partly supersedes [0005](0005-approvals-stay-in-the-real-terminal.md) (workflow launch prompts in the
real terminal), for these sessions only. Changes ATT-03 in the Switchboard PRD, and the Plan PRD non-goals
"No automatic agent starts" and "No automatic approval of … launches", and DSP-04.

## Context

The coding factory turns a ready issue into a pull request. Today every agent starts only when Simon
starts it (Plan PRD DSP-04), and Simon's global instructions make Claude Code ask him before every
workflow launch (`"ask": ["Workflow"]`). With one prompt per launch, a factory run would stop for Simon
many times per issue.

## Decision

1. **Switchboard starts an Agent in Chief only after Simon approves.** Simon picks a ready issue (or a
   batch) in Switchboard and approves the run. Switchboard then starts one Claude Code Agent in Chief per
   issue, in a Switchboard-owned tmux session (CTL-01).
2. **The Agent in Chief clarifies with Simon first.** It reads the issue, asks its questions and shows its
   workflow plan: phases, agents, models, every agent prompt, and the delivery checkpoint. Simon answers
   and approves in Switchboard, never in the terminal. Nothing else starts before that approval.
3. **After that approval, the Agent in Chief launches its sub-agent workflows itself**, without a launch
   prompt for each one. That is this repository's local exception to the global rule (see `CLAUDE.md`).
4. **The other rules stay as they are:**
   - at most the `medium` size (fewer than 10 agents) per workflow;
   - at most 2 Agent in Chief runs at once (the agreed work-in-progress limit of 2 to 3; a higher limit
     needs Simon's OK). A batch waits in a queue beyond that;
   - the approval of a batch shows the total number of agents and their models across its issues;
   - test-first, the hook and coverage gates;
   - one push per PR;
   - the two-round stop;
   - no merge, force-push, deploy, rerun or `workflow_dispatch`.
   The Agent in Chief stops and asks Simon in Switchboard when a requirement conflicts, a decision is
   needed or the plan it approved no longer fits.
5. **Simon merges.** The run ends at a PR ready for his review.

## How the exception is applied

The `ask` rule in `~/.claude/settings.json` stays for every other session. Only the factory's Agent in
Chief sessions get the exception. The exact Claude Code setting for that is chosen and checked against
the Claude Code documentation when the launch is built (CF-3). If no setting can limit the exception to
those sessions, the work stops and Simon decides.

## Alternatives considered

- **A prompt for every workflow launch (the global rule):** Simon stays in every step, but a run stops
  many times per issue. Rejected by Simon.
- **Switchboard starts the sub-agents itself:** Switchboard would need the orchestration the Agent in
  Chief already has. Rejected.

## Consequences

- Positive: Simon approves once per issue, after the Agent in Chief has clarified it with him.
- Negative: workflows start without a per-launch prompt. The approved plan, the size limit and the
  forbidden-action list are the controls, so the plan Simon approves must show every agent prompt.
- The Plan PRD non-goal "No automatic agent starts" and DSP-04 are narrowed: the Agent in Chief never
  starts without Simon, and its sub-agents start only within the run he approved.

## Validation

- Switchboard starts no Agent in Chief without a recorded approval for that issue, and starts it at
  most once per approval (one reply file per target, ADR-0013).
- A disposable Agent in Chief session checks that the exception applies to it and that a normal
  session still asks before a workflow launch.

## Review trigger

A need to merge, deploy or run larger than `medium` without asking, or a Claude Code change to how
workflow launches are approved.
