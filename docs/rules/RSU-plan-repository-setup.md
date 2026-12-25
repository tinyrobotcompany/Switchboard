# S8 — Repository setup and A4

Simon approved the new-repository bootstrap exception on 24 December 2026.
This extends the S7 stopping point in ADR5. A4 is the end of this iteration.

- RSU1 Resume only after A3. Check recorded stack, PRD and decisions before setup.
  Preserve the approved documents exactly. Stop on missing, altered or linked inputs.
- RSU2 Only a new, empty project may receive a single initial main commit containing the
  standard template and engineering controls. Use the repo-only profile. Verify the destination,
  private GitHub repository, hooks and five required checks. Never bootstrap over an existing
  repository. On interruption inspect and resume, never repeat the exception.
- RSU3 Prepare one chore/ PR against main. Transfer approved documents for new projects.
  Preserve existing projects and their documents. AGENTS.md is authoritative, CLAUDE.md
  points to it. Include project-specific delivery, test, review and reporting instructions.
  Propose reusable project skills where warranted. No app implementation, cloud or backlog.
- RSU4 The planner records one verified open setup PR and its reviewed head. The Plan tab links
  only to that project's GitHub PR for A4. Never offer an in-tab decision or accept a reply
  for A4. Request revisions on the same PR and explicitly refresh its reviewed head.
- RSU5 Only Simon's verified merge of that head and matching documents completes S8. Reject
  wrong accounts, wrong repositories or branches, unrelated files, closed unmerged PRs, changed heads and
  unverifiable evidence. Check required gates before recommending merge. Record A4 approval
  and S8 completion once, show completion and stop before S9.

## Boundaries

Keep the existing plan lock, atomic save, private snapshots, 1 MiB limits and cleanup on failure.
Validate names, URLs and paths before use. Treat documents as data. Use fixed GitHub routes,
bounded reads and argument arrays without a shell. No credentials in plans or logs. Support
macOS and Linux. Preserve unrelated work. Reuse keyboard-accessible links and planner connection
controls. An unreadable plan or stale link offers no action on a PR.
