# 0013. Simon's replies are separate files, each created once

## Status

Accepted (on merge of the pull request that adds this record). Supersedes the "Who writes what" and
"Acts once" parts of ADR-0011.

## Context

ADR-0011 has Switchboard write Simon's replies into `plan.json`, the file the planner writes too, with
a revision check before each write. Writing the contract (SWB-085) showed the flaw: the check and the
rename are two steps, so if the planner writes between them, one of the two writes is lost. Two writers
of one file cannot both be safe without a lock that both agents and Switchboard would have to honour.

## Decision

- **One writer per file.** The planner alone writes `plan.json`. Switchboard writes only new files in
  the plan's `replies/` folder, one per reply, and never changes or deletes one.
- **Acting once by file name.** A reply that acts (an answer, "later", "not applicable", "questions
  done", approve, request changes) is created with exclusive create under the fixed name
  `<target>-r<revision>.json`. A second click, a reload or a second tab cannot create it again.
  Comments, which may be many, get a time and a random suffix.
- **Checked twice.** Switchboard refuses a reply the plan state already rules out (old revision, an
  answered question, an approval not waited for). The planner checks each reply again when it reads
  it, and records a refusal in the history when the plan had moved on.
- **Done replies** are moved by the planner to `replies/done/`, so `replies/` holds only what is still
  to be read.
- The rest of ADR-0011 stands: the state folder, the fixed notice line, and treating every file as
  untrusted.

The exact formats are in `docs/contracts/plan-state.md`.

## Alternatives considered

- **Keep ADR-0011 as written, with a lock file:** both sides must honour the lock, and a crashed
  agent leaves it held. Rejected.
- **Switchboard appends to a log file the planner reads:** one file with two writers again, and
  half-written lines to handle. Rejected.
- **Do nothing:** a lost answer or approval would be rare, but silent. Rejected.

## Consequences

- Positive: no write can be lost; acting once is enforced by the file system, not by timing.
- Positive: each reply is its own record, easy to test with fixture files.
- Negative: the planner has one more folder to read and tidy.
- Risks: replies left unread if the planner stops. Visible: the Plan tab shows "waiting for the
  planner" while `replies/` is not empty.

## Implementation plan

SWB-085 (this contract and its fixtures), SWB-087 (planner skills read replies), SWB-089 (Switchboard
writes replies).

## Validation

`.github/scripts/plan-contracts.test.mjs` (file names, refusals); SWB-089's tests (exclusive create,
double click, second tab).

## Review trigger

A planner that cannot read a folder of files, or a need for replies from more than one person.
