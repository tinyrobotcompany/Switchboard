# S7 — Architecture decisions and A3

Simon approved these two paths on 23 December 2026. They supersede the S6 stop in PRD4.
No repository setup, later step, automatic merge or implementation is included.

- ADR1 Continue an A2-approved plan from its recorded PRD and stack without repeating intake.
  Write one numbered Markdown record per significant decision and an index. Cover each approved
  change from the standard. Keeping the standard alone requires no ADR. Explain a zero-decision set.
  Preserve existing numbering and unrelated records. Include alternatives, trade-offs and validation.
- ADR2 Publish one private S7 snapshot with requirement-style parts for the decisions. Verify its
  recording before rendering or accepting a decision. Show an expandable summary and safe Markdown
  for each record. Refuse missing, changed, malformed, oversized or linked files. Mask secrets.
- ADR3 Comments on one decision or the whole set leave A3 open. A confirmed change request returns
  S7 to revision with its feedback and requires a changed draft. Never carry a decision across rounds.
  Preserve unsent text and show the submitted version on the receipt.
- ADR4 New projects keep their documents with the plan. Only explicit Plan tab approval closes A3.
  Do not create a repository. Existing projects use the S6 docs branch for one PR containing the
  approved PRD, index and ADRs. Show the PR link instead of Approve. Reject direct approval replies.
- ADR5 Only the planner checks GitHub. Verify the project's PR, reviewed head and document contents.
  An open, closed unmerged, changed or unverifiable PR cannot complete S7. The owner's verified merge
  records A3 and S7 once. Both paths show completion and stop before S8.

## Boundaries

Keep the existing plan lock, atomic save, private files, cleanup on failure, opening revision and
one decision per round on macOS and Linux. Limit the snapshot to 1 MiB. Never execute document text.
Use fixed paths, validated identifiers, HTTPS GitHub PR links and argument arrays without a shell.
Switchboard holds no GitHub credentials. Keep confirmation keyboard and focus handling, isolate the
background, disable duplicate actions and dismiss stale confirmations when the plan moves on.

For ADR1 and ADR5, reuse the exact S6 docs branch identified by its worktree and approved PRD.
An existing index may start above 0001 or have gaps. For ADR2 a well-formed file with changed
bytes also fails. For ADR3 keep the change request text and reopen S7 for revision. For ADR4
allow comments and change requests on both paths even when direct approval is unavailable.
