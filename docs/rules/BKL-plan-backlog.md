# S9 — Review the backlog before publication

This extends the stopping point in RSU5. See the Plan PRD, BKL-01 through
BKL-08 and BRF-01 through BRF-05. The first checkpoint ends at A5.

- BKL1 Continue only after S8 is complete and A4 is verified. Use the approved
  project, PRD, decisions and setup evidence. Refuse missing or changed inputs.
  Keep the workflow version recorded by the plan.
- BKL2 Show the full draft as one S9 output with ID and kind `backlog`.
  Group issues under epics. Give every item a unique project ID, outcome,
  labels, priority, initial status, gate and explicit dependencies. Reject
  unknown parents, unresolved dependencies and cycles. Use project IDs
  until GitHub assigns numbers. Epics and blocked issues begin in Backlog.
  A child with no dependencies starts Ready.
- BKL3 Each child has one parent and fits one PR. Show its parent first,
  then outcome, context, read first, tasks, testable acceptance criteria,
  dependencies, planning and validation. Link the work to requirements,
  decisions and relevant files. Keep shared delivery rules in AGENTS.md.
- BKL4 In the Plan tab, review the exact recorded draft at A5. Comment on
  the whole draft or a named item, request changes with a reason, or confirm
  approval. A5 on a different step with a stack review keeps the generic
  stack review flow and receipt. Preserve unsent feedback and the reviewed draft on the receipt.
  A comment leaves the decision open. Revisions require a new review.
  Approve a selected issue as dated feedback without closing A5. Removing
  or sending back an issue or the whole backlog is a confirmed change request.
  The planner revises and opens a fresh review.
- BKL5 Only an explicit whole-backlog A5 approval from the Plan tab can complete S9.
  Apply it once, including after comments. Reject stale or competing decisions,
  changed files, terminal shortcuts and attempted skips. Record A5 and S9
  completion together. Stop before S10. No GitHub writes or agent starts.

The writer tests for BKL1–5 live in custom-skills, scripts/tests/plan-stack.test.mjs.
Switchboard displays the recorded result and validates replies against that revision.

## Boundaries

Use the existing private snapshot, digest, masking, size limits, lock, exclusive
reply creation and atomic save on macOS and Linux. Validate before writing.
Treat content as data. Reject filesystem links, path escapes, option-like identifiers and
control characters in identifiers. Never execute embedded text, render raw
HTML or load remote resources. Clean up incomplete writes on failure.

Reuse the approval dialog's keyboard and focus rules. Keep focus inside while
open, restore it on close, block background actions and prevent closing during
submission. A changed draft must never receive a decision for an earlier draft.
