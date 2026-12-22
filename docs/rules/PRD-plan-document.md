# S6 — Review the product requirements document

These rules extend APB1 and APU1 and replace the old stopping point in PTC8 and PTC13.

- PRD1 After A1 the planner can continue S6 from existing answers. For a new project the private
  Markdown copy is the deliverable. For an existing repository it mirrors docs/PRD.md on a dedicated
  docs branch. No PR, repository creation or later steps. A2 approval ends the iteration.
- PRD2 Read only the recorded S6 document named prd. Apply the same file, size, revision and masking
  safeguards as A1. Check the recorded digest before showing the Markdown. Refuse missing, changed,
  empty or invalid UTF-8 content. Never render HTML or fetch embedded resources.
- PRD3 Offer Review A2 only for the single PRD. Send comments for the whole draft or a named
  requirement without deciding. Confirm approval or a nonblank change request against the displayed
  revision. A new draft needs a new review. Preserve normal delivery and stale decision safeguards.
- PRD4 Show the submitted document on the receipt. After approval show S6 complete without suggesting
  later work is underway. Previously paused A1 plans can continue through the existing planner.
  Do not silently drop an unsent comment on approval or send it against a different approval round.
  The list does not present S7 as active. Only a fresh A2 review can accept a new draft.

## Boundaries

Use the existing same-origin routes and plan lock on Mac and Linux. Treat paths and Markdown as data.
Read at most 1 MiB from a plain file. Save a private snapshot with a unique filename and publish its
record and wait together. A failed save removes the unpublished file. Ignore stale decisions.
Reuse the existing keyboard, focus, cancellation and pending-send rules for confirmation dialogs.
