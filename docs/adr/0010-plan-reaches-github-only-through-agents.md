# 0010. Plan reaches GitHub only through agents

## Status

Accepted; partly superseded on 2026-12-22 by [0016](0016-switchboard-uses-git-and-github.md): Switchboard may
now read GitHub through fixed `gh` commands. The board copy and its checks still stand.

## Context

Plan (`docs/plan/PRD.md`) shows a project's GitHub board, issues and pull requests, and creates
issues once Simon approves a backlog. Switchboard today makes no network calls of its own, apart from
the daily update check that ADR-0004 allows. Simon's `gh` login can push code and change his
organisation (`repo`, `workflow`, `admin:org`, `project`). If Switchboard used it, a bug that let a web
page drive Switchboard would reach GitHub with those rights.

Simon decided on 2026-12-14 that everything that touches GitHub goes through agents (Plan PRD D-04).

## Decision

- **Switchboard never contacts GitHub.** It runs no `gh` or `git` command, makes no GitHub request and
  stores no GitHub token. ADR-0004's network rule stays exactly as it is.
- **Agents read GitHub.** The `plan-board-copy` skill reads the board, the plan's issues and their
  pull requests with the agent's own tools, and writes a **board copy** file next to the plan's state
  file (ADR-0011): `<state>/plans/<plan-id>/board.json`, with the time it was made.
- **Agents write GitHub.** Creating issues, labels and board items, and applying approved plan
  changes, is done by the planner agent, after Simon's approval (BKL-06, FBK-02), under its own
  permission prompts.
- **Switchboard reads the board copy** like any other untrusted file: schema check, size limit, secret
  masking, safe Markdown view. It shows the copy's age, and a Refresh button that asks for a new copy
  (Plan PRD D-14 decides who makes it).

## Alternatives considered

- **Switchboard calls the local `gh`, read-only, from a fixed list of commands:** live to the minute,
  but it gives Switchboard a path to a token with write rights, and needs an exception to ADR-0004.
  Rejected by Simon.
- **Switchboard calls the GitHub API with its own read-only token:** a second secret to store and
  rotate, against SEC-04. Rejected.
- **Do nothing (no board in Switchboard):** keeps Switchboard simple, but loses Goal 4 of the Plan PRD.

## Consequences

- Positive: Switchboard's security model is unchanged; there is no new network path or secret.
- Positive: every GitHub write happens in an agent's terminal, where Simon's approvals already apply.
- Negative: the board in Switchboard is only as fresh as the last copy, minutes rather than seconds.
- Risks: an agent writes a wrong or hostile board copy. Mitigated by treating it as untrusted
  (schema, size limit, masking, no HTML), and by linking every issue to GitHub for the real state.

## Implementation plan

PL1: board copy schema and fixtures. PL4: Build view reading the copy, Refresh, `plan-board-copy`.

## Validation

- A test shows no Plan code path starts a process other than tmux, or opens a network connection.
- Fixture tests: an invalid, oversized or HTML-bearing board copy is rejected or shown as text.

## Review trigger

A need for live board updates that minutes-old copies cannot meet.
