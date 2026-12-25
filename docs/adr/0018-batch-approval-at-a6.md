# 0018. Simon may approve a batch of ready issues at A6; the factory starts them in his order

## Status

Accepted (on merge of the pull request that adds this record). Decided by Simon on 2026-12-25 (#244). Amends
points 1 and 4 and the Validation of [0017](0017-factory-agent-in-chief.md): its queue, where a queued issue waited
for Simon to start it again, is replaced by the two ways below. The rest of 0017 stands.

## Context

ADR-0017 lets the factory start an Agent in Chief only when Simon starts it for one issue, with at most 2 runs at
once and nothing starting on its own. Simon wants a direct path from planning into building: once a plan's issues
are on the board, he wants to choose which of them are built, and in what order, in one step, without returning to
start each one as a slot frees. Plan mode agreed on #243 that the plan workflow's A6 (S11 Build), in the Plan tab,
is that approval.

## Decision

1. **Simon starts issues in one of two ways.**
   - **One at a time:** he starts an issue himself, as 0017 says. A third start while 2 run is refused.
   - **As a batch:** at A6, in the Plan tab, he approves several ready issues in his order. That approval is his
     start for each of them. Switchboard starts them in that order, each one as soon as fewer than 2 runs are going,
     so with both slots busy the next one waits until a run ends. He can take an issue out of the batch until it starts.
2. **Nothing else starts a run:** not a ready status, not a retry, and not an issue Simon did not approve.
3. **No terminal approval is relaxed** (ATT-03, ADR-0005): every Agent in Chief still asks Simon about its issue
   first, every workflow launch still needs his approval in Claude Code's launch prompt, and he merges every PR.
4. **Approvals stay in the Plan tab.** A6 is given there, never in a terminal.

## Settled before batch dispatch is built

Batch dispatch is not built yet. Its rules (#244) must settle each of these, and show them to Simon, before any
batch code:

1. Each batch start checks again, at that moment, everything a single start checks (FR3 to FR6): the issue is
   still open and Ready, has no run, and its repository has a known folder. Whether an issue that fails is skipped,
   held or reported to Simon.
2. What notices that a run has ended, so the next issue starts without waiting for a board read (FR9).
3. How single starts and batch starts share the 2 slots, and which wins when both want a freed slot (FR6).
4. How each issue starts at most once from a batch, given that A6 is one reply for several issues (ADR-0013), and
   how a later A6 in the S11 and S12 loop is told apart from a repeat.
5. How the order and a removal are recorded, given that a reply file is created once (ADR-0013, PIX-09) and A6
   offers Approve and Request changes (PIX-04).
6. What a failed start, or a run that ends at once, does to the rest of the batch, so a fault never runs through
   every approved issue.
7. Whether a batch survives a Switchboard restart, and if so that it resumes only when a slot is free and every
   check passes again.
8. Each issue appears in a batch once, from the plan's repository.

## Alternatives considered

- **Keep single starts only (0017 as it was):** no new rules, but Simon has to come back for every issue.
  Rejected by Simon on 2026-12-25.
- **Approve a batch, but start each one with a click when a slot frees:** no automatic start, but it keeps the
  wait Simon wants to remove. Considered on 2026-12-25; Simon chose automatic starts.

## Consequences

- Positive: a plan's approved issues are built one after another without Simon returning for each start.
- Negative: starts now happen while Simon may be away. Before its first question to him, a batch start opens the
  Agent in Chief's terminal, which creates its branch and worktree and reads the issue's brief and `AGENTS.md`
  (DSP-01, DSP-02), and so uses plan usage. It then waits for his answer. No workflow launch, push, PR or merge
  happens without him.
- The plan workflow's S11 and A6 wording, in custom-skills, must change to match (ADR-0012). That is plan mode's
  work, and it comes with a new workflow version. Until then the Plan PRD's S11 row, which is that workflow word
  for word, still says Simon starts each agent.

## Validation

These replace 0017's Validation.

- A third single start while 2 run is refused.
- Switchboard starts each Agent in Chief at most once per start, whether Simon started it or approved it in a batch:
  a single start because each request starts at most one run, starts are taken one at a time, and an issue that
  already has a run is refused (FR1, FR5, FR6); a batch start by the mechanism settled under point 4 above (#244).
- No run starts without Simon's start or his A6 approval for that issue.
- A batch issue starts only while fewer than 2 runs are going. When both slots are busy, the next approved issue
  waits until a run ends.
- An issue Simon took out of the batch never starts from it.

## Review trigger

A wish to raise the limit of 2 runs, or to start issues that Simon did not approve.
