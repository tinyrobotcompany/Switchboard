# 0017. The factory starts an Agent in Chief per issue; Simon approves every launch

## Status

Accepted (on merge of the pull request that adds this record). Decided by Simon on 2026-12-22.
Points 1 and 4 and the Validation amended on 2026-12-25 by [0018](0018-batch-approval-at-a6.md): an issue Simon
approved in a batch at A6 also counts as his start. Point 4's queue is replaced: a third single start while 2 run is
refused, and only issues approved at A6 start on their own, in his order, as slots free.

## Context

The coding factory turns a ready issue into a pull request. It needs one session that owns the issue from
start to finish: it clarifies the issue, plans the work, launches the sub-agent workflows and reviews the
result. Simon's rules already describe that role, the Agent in Chief, and require his approval in
Claude Code's launch prompt for every workflow launch (ADR-0005, ATT-03).

## Decision

1. **Switchboard starts an Agent in Chief only when Simon approves an issue.** Simon picks a ready issue
   in Switchboard and starts the run. Switchboard then starts one Claude Code Agent in Chief for it, in a
   Switchboard-owned tmux session (CTL-01). This is Simon starting the agent, as DSP-01 and DSP-04 require.
2. **The Agent in Chief clarifies with Simon first.** It reads the issue, asks its questions and shows its
   workflow plan: phases, agents, models, every agent prompt, and the delivery checkpoint.
3. **Simon approves every workflow launch in Claude Code's launch prompt**, as his central rules say.
   No rule is relaxed: there is no exception in this repository (Simon, 2026-12-22).
4. **At most 2 Agent in Chief runs at once** (the agreed work-in-progress limit of 2 to 3; a higher limit
   needs Simon's OK). Further issues wait in a queue, and a queued issue starts only when Simon starts it
   again once a run ends; nothing starts on its own (Plan PRD DSP-04).
5. **Simon merges.** A run ends at a PR ready for his review.

## Alternatives considered

- **The Agent in Chief launches its workflows without a prompt after Simon approves its plan:** fewer
  stops per issue, but it needs exceptions to several central rules and to ADR-0005. Considered, then
  dropped by Simon on 2026-12-22.
- **Switchboard starts the sub-agents itself:** Switchboard would need the orchestration the Agent in
  Chief already has. Rejected.

## Consequences

- Positive: no approval rule changes; Simon sees every launch.
- Negative: a run stops at each workflow launch until Simon answers in the terminal. Switchboard's
  existing "Launch prompt waiting" card (ADR-0005) shows him where.

## Validation

- Switchboard starts no Agent in Chief without Simon's start for that issue, and starts it at most once
  per start (one reply file per target, ADR-0013).
- A third run waits until one of the two running ones ends.

## Review trigger

A wish to approve less often than every launch.
