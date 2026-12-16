# 0011. A plan state file joins the planner and the Plan tab

## Status

Accepted (on merge of the pull request that adds this record). Its "Who writes what" and "Acts once" parts are superseded by ADR-0013.

## Context

Simon runs the planning workflow from the Plan tab: the planner's questions appear as cards, its
drafts appear rendered, and he approves with buttons (Plan PRD PIX). The planner is an agent in a
terminal. The two need a shared, testable record of where the plan stands, and a way for Simon's
clicks to reach the planner. Simon decided on 2026-12-14 to use a state file (Plan PRD D-12).

Committing that file to the target repository would need a pull request for every answer, since
nothing reaches `main` without Simon's merge. So it lives outside the repository.

## Decision

- **One state file per plan**, `<state>/plans/<plan-id>/plan.json`, under Switchboard's own state
  folder (the folder that holds `drops/`). Folders are 0700 and files 0600, like dropped files.
- **What it holds:** the idea and repository; the workflow version and a copy of its definition
  (ADR-0012); each step's status; the open questions with their likely answers; each output to show
  (as Markdown text or file paths inside the plan folder); the approval the planner waits for; and the
  dated history of answers, approvals and requests for changes.
- **Who writes what:**
  - The planner writes everything except Simon's replies.
  - Switchboard writes only Simon's replies (answers, approvals, requests for changes, comments), and
    only through the existing authenticated API (ADR-0004).
  - Every write replaces the whole file atomically (write to a temporary file, then rename).
- **Acts once (PIX-09):** the file carries a `revision` number that the planner raises on each change.
  Switchboard writes a reply only if the revision is still the one Simon saw, and only for the
  approval the planner is waiting for. A double click, a reloaded page or a second tab gets "already
  answered" or "the plan has moved on".
- **Telling the planner:** after writing a reply, Switchboard sends one fixed line to the planner's
  Switchboard-owned session, only when it is waiting for input: "Simon replied in the Plan tab. Read
  the plan state file." It never types the answer itself. Answers given in the terminal are written to
  the file by the planner, so both places show the same state.
- **Reading:** Switchboard watches the file as it watches session logs, and treats its content as
  untrusted (schema check, size limit, secret masking, safe Markdown view).

## Alternatives considered

- **State file in the repository:** gives a record in Git, but each answer would need a pull request.
  Rejected; the record that matters (approval dates, decisions) still reaches the repository through
  the PRD header (WF-06) and the issues.
- **Switchboard types the answers into the planner's terminal:** no file needed, but quick replies are
  limited to permission prompts (ADR-0005), long answers are fragile to type, and nothing is recorded.
  Rejected.
- **Claude Code hooks as the channel:** Claude-only, against Goal 6 (Codex equally). Rejected.
- **Do nothing (terminal only):** works today, but loses the visual workflow Simon asked for.

## Consequences

- Positive: easy to test with fixture files; the history is a record of every decision.
- Positive: the planner and the tab cannot disagree for long: both read the same file.
- Negative: the planner writes outside its repository, which may raise a permission prompt in its
  terminal. To be checked in PL1 (Plan PRD §10, "Not yet verified").
- Risks: a hostile file content. Mitigated as for the board copy (ADR-0010). A lost reply if the
  planner overwrites the file meanwhile: mitigated by the revision check on both sides.

## Implementation plan

PL1: JSON schema, fixtures and the reader. PL2: replies, revision check and the fixed notice line.

## Validation

- Tests: a reply with an old revision is refused; a second identical reply is refused; a reply to an
  approval the planner is not waiting for is refused.
- Tests: the notice line is sent only to the plan's own Switchboard-owned session, only when it is
  waiting for input, and is always the same fixed text.

## Review trigger

A planner that is not a terminal agent, or a need to share plans between machines.

## Addendum (2026-12-15, #170): starting a plan

Switchboard, not the planner, now makes the plan folder when Simon starts a plan from the Plan tab. It writes only
`start.json` there (0600): the idea, repository, agent and terminal, as Simon gave them. The planner still writes
`plan.json`, from that file, with `plan-state start --from`. The planner starts with one fixed first message that
names only the plan folder, so the idea never reaches a command line or a terminal (Option A, agreed by Simon).
For a new repository, Switchboard creates the empty folder Simon chose, inside his home folder. Details:
docs/contracts/plan-state.md, "Starting a plan".

## Addendum: answers from the Plan tab (2026-12-16, #171)

Simon's answers are sent from the Plan tab, and the planner is told with the fixed line only when its turn has
finished, only in the terminal Switchboard recorded in `start.json`, and again only after a session update newer than
the last line. **Accepted risk (Simon, 2026-12-16):** text half-typed in the planner's terminal and not sent is sent
together with the line. Simon no longer types in the planner's terminal, and clearing its input could lose his text.
