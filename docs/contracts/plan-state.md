# Plan state contract (SWB-085)

How the planner and the Plan tab share a plan (ADR-0011, ADR-0013). Each plan has its own folder under
Switchboard's state folder:

```
<state>/plans/_workflows/<name>-<version>.json   each workflow version the plans follow (ADR-0014)
<state>/plans/<plan-id>/          0700
  plan.json                       the plan state, written by the planner only
  <output>.md | <output>.json     what a step produced (the PRD, …), written by the planner
  board.json                      the board copy, written by an agent (board-copy.md)
  replies/<name>.json             Simon's replies, written by Switchboard only
  replies/done/<name>.json        replies the planner has acted on, moved there by the planner
```

Files are 0600. `<state>` is `~/.switchboard` unless `Switchboard__StateDirectory` says otherwise.

| File | Schema | Size limit |
|---|---|---|
| `plan.json` | [`plan-state.schema.json`](plan-state.schema.json) | 1 MiB |
| A workflow version | `plan/workflow.schema.json` in `custom-skills` | 256 KiB |
| An output file | Markdown for `document`; for `stackReview`, [`stack-review.schema.json`](stack-review.schema.json), see [stack-review.md](stack-review.md); S7 `files` use the decisions format below | 1 MiB |
| A reply | [`plan-reply.schema.json`](plan-reply.schema.json) | 16 KiB |
| `board.json` | [`board-copy.schema.json`](board-copy.schema.json), see [board-copy.md](board-copy.md) | 4 MiB |

A file over its limit, not valid JSON, or not matching its schema is refused as a whole: the Plan tab
shows "This plan's file could not be read" and keeps the last good state. The rules a schema cannot
express are in `.github/scripts/plan-contracts.mjs` (`planProblems`, `replyProblems`, `replyFileName`,
`boardProblems`); the backend applies the same rules.

## plan.json

| Field | Meaning |
|---|---|
| `schemaVersion` | `1`. |
| `id` | The folder name: lower case, digits and `-`, at most 64 characters. |
| `revision` | Raised by the planner on every write. The tab submits the revision Simon saw. See approval waits below. |
| `updatedAt` | When the planner last wrote the file. |
| `idea` | Simon's idea, as he typed it (at most 4,000 characters). |
| `repository` | `path` (absolute; for a new repository the folder it is created in, or `null` when not yet chosen), `name` (`owner/name`, `null` until known), `isNew`. |
| `planner` | `agent` (`claudeCode` or `codex`) and `terminal`, the Switchboard-owned tmux session it runs in, or `null` when none runs. |
| `workflow` | The `name` and `version` of the workflow the plan follows. At intake the planner copies `plan/workflow.json` from `custom-skills` to `<state>/plans/_workflows/<name>-<version>.json`, unless that file is already there (ADR-0014). Switchboard draws the steps and questions from that file only, and checks it against the workflow's schema. |
| `steps[]` | One per workflow step, in the same order: `status` (`notStarted`, `working`, `waitingForSimon`, `done`, `notApplicable`), and for `notApplicable` its `notApplicableReason` and `decidedBy` (WF-03). No step is `working`, `waitingForSimon` or `done` while an earlier one is `notStarted` (WF-02); a change approved in A7 may reopen an earlier step while later ones stay `done`. |
| `waitingFor` | What the plan waits for from Simon, or `null`: `answers` (open questions in S3, S4 or S8), `followUpsDone` (S4's exit: Simon says the questions are done; only in S4), or `approval` with the `approval` id it closes and the `outputs` to read. `answers` names S3, S4 or S8 and that step has at least one open or "later" question. The named step is the only one whose status is `waitingForSimon`. |
| `questions[]` | Base questions (`Q-NN`, step S3, ids from the workflow; once S3 is `done`, every one of them is present and `answered` or `notApplicable`) and follow-up questions (`F-NN`, step S4 or repository setup at S8): `text`, `proposed` (an answer found in the repository scan, for Simon to confirm), `options` (at most 6 likely answers), `blocking`, `status` (`open`, `answered`, `later`, `notApplicable`), and for any but `open` its `answer`, `answeredAt` and `source` (`tab`, `terminal` or `scan`). |
| `outputs[]` | What steps produced: `id`, `step`, `title`, `kind` (`document`, `stackReview`, `backlog`, `files`), `file` (a plain name in the plan folder, never a path), `pullRequest` (its URL once opened) and `parts` (the pieces Simon can comment on one by one, PIX-05: requirement IDs, ADRs, issues, stack rows). |
| `history[]` | Every answer, approval, request for changes, comment, finished step and recorded output, with its date, `target` (`Q-NN`, `F-NN`, `SN` or `AN`), `text`, `by` (`simon` or `planner`) and `source` (`tab`, `terminal` or `planner`). A recorded output (`outputRecorded`) is by and from the planner, its `target` is the output's own step and its `text` is `<output id> sha256 <64 lowercase hex>`. Never rewritten, only added to. |

## Reading plans (#168)

Switchboard reads `<state>/plans/<id>/plan.json` and the workflow copy it follows, never through a symbolic link and
only for an id matching `planId`. A plan file over 1 MiB, or a workflow copy over 256 KiB, that is not valid JSON or is
refused by the schema or the rules is not used: a plan read well before keeps its last good state, marked
`unreadable`; one never read well is not listed. Secrets in every string are hidden, except identifiers the schema
limits to a pattern (`id`, `step`, `approval`, `target`, `file`, `terminal`, `workflow.name`).

Both endpoints need the session cookie and Switchboard's Host. Like every `GET`, they do not check Origin, which
ADR-0004 rule 4 requires only of state-changing requests; no CORS headers are sent, so another site cannot read them:

| Request | Answer |
|---|---|
| `GET /api/plans` | `{ "plans": [ entry ] }` |
| `GET /api/plans/{id}` | one `entry`, or `404` for an invalid or unknown id |
| `GET /api/plans/{id}/outputs/{output}` | `{ "output": { id, title, kind, parts }, "revision", "review" }` for a stack review, the S6 PRD or S7 decisions |

An `entry` is `{ "plan": <plan.json, masked>, "workflow": { name, version, steps: [{id, name}], approvals: [{id, step,
what}] } | null, "unreadable"?: true }`; `workflow` is `null` when the copy cannot be read. Changes reach the event
stream as `plan` and `planRemoved` events (session-model.md).

**S7 decisions.** Output `adrs` (kind `files`) names one private JSON snapshot. Its `index` is
Markdown and `decisions` lists the reviewed files in part order. Each entry has a numbered
`file` such as 0007-local-storage.md, a stack `layer` ID or null, a `title` and `markdown`.
Part ADR-0007 names that decision. The endpoint checks the latest S7 recording and returns
the masked snapshot in `review` and the masked output metadata including `pullRequest`.
A3 accepts comments and change requests. New projects have no PR and accept direct tab
approval. For existing repositories only the planner verifies the merged PR and records A3.

**S6 PRD.** For output id `prd`, step S6, kind `document`, the same endpoint returns the masked UTF-8
Markdown string in `review`. The output names its requirement parts. The same file and revision checks
apply. Reject empty, invalid or unrecorded text or a mismatch with the latest S6 PRD recording (409).
The planner opens A2 with a new snapshot, its digest and opening revision in one state update.
A comment can name a requirement. A change request requires a new draft. A2 approval ends S6.

**S8 repository setup.** The planner stores a private JSON receipt as output `setup`, kind
`files`, with the project PR URL in `pullRequest`. The receipt binds the PR, head and
reviewed file digests. The Plan tab uses the existing plan metadata to link to that
repository’s PR. No A4 replies are accepted. Resume the planner to verify the merge,
record A4 approval and S8 completion and clear the wait. S9 starts only on a separate request.

**S9 backlog.** Output `backlog` has step S9, kind `backlog` and one part per epic or issue,
identified by project ID. The output endpoint returns the masked UTF-8 Markdown snapshot
after checking the latest S9 record (`backlog sha256 <hex>`). Recheck on every A5 reply.
Issue-level approval is a dated comment on that part. Removal and revision go through
confirmed change requests that name the item or whole draft. Only a whole-draft approval
finishes S9. The writer verifies A4, the approved inputs and the snapshot before accepting it.
No GitHub writes happen at A5.

**A stack review (APB1 to APB6, APB20).** `GET /api/plans/{id}/outputs/{output}` serves the output named in the checked
`plan.json`, read from that plan's folder by its own `file` name, never by anything in the request: opened once by the system's
own `open`, never following a link and never waiting on a pipe, and read only through that handle, a plain file of at
most 1 MiB. It is checked with `stack-review.schema.json` and then by the
stack review rules (shared cases in `test/fixtures/plan/stack-review-cases.json`), and every string is masked as in
plan reads. An unknown plan or output is `404`; an unsupported output is `404`; a review that is a link, a folder, a named pipe, over 1 MiB, or refused by its schema or rules is `409` with the
first problem, never shown in part. A missing review makes the plan break its own rules, so it is `404` like any
refused plan. `revision` is the plan's revision, read before and again after the review file; when the two differ the answer is
409 "The plan changed while it was read. Try again." A decision on the review is sent for that revision. The planner
changes the review only after reading a decision on it, then records a new revision; a second decision for a decided
revision is refused (APB10), so no decision acts on a review that changed under the same revision. This is a rule
the planner keeps (it never rewrites the review on comments alone); the server does not enforce it (#210).

## Starting a plan (#170, #197)

`POST /api/plans` starts a plan. Like every state-changing request it needs the session cookie, Switchboard's Host and
its own Origin (ADR-0004). The body is `{ "idea", "repository": { "path", "name", "isNew" }, "agent" }`:

- an existing folder: `path` is a folder inside the home folder, `name` is `null`, `isNew` is `false`;
- a new project (#197): `path` is the folder to create, whose parent is an existing folder inside the home folder and which
  must not exist yet; `isNew` is `true`. Switchboard creates the empty folder. `name`, its GitHub repository as
  `owner/name`, is optional (`null` by default): nothing in planning creates a GitHub repository, so the name is only
  recorded for later steps.

Switchboard makes `<state>/plans/<id>/` (0700), with an id taken from the GitHub name, otherwise the folder name, and made unique,
and writes `start.json` there (0600, never replaced):

```json
{ "schemaVersion": 1, "idea": "…", "repository": { "path": "/Users/simon/Projects/plant-care", "name": "owner/plant-care", "isNew": true }, "agent": "claudeCode", "terminal": "<tmux session id>" }
```

It then starts the planner in a Switchboard-owned terminal in the repository folder, with one fixed first message
that names only the plan folder. The idea reaches the planner only through `start.json`, which the planner reads
with `plan-state start --from <plan>/start.json`; nothing Simon typed is passed on a command line or typed into a
terminal. The answer is `201 { "id", "terminal" }`.

Every refusal is `{ "error": "<a sentence the Plan tab shows as it is>" }`: `400` for an empty or too long idea,
an unknown agent, a folder outside the home folder or missing, a folder path with a control character or (existing or new) over the schema's
1,024 characters, a new folder name over 255 bytes or starting with `-`, or a GitHub name not `owner/name` or with a part
starting with `-`; `409` when the new
repository's folder already exists, or while a plan for the same folder is still starting (its `start.json` is
under ten minutes old and its planner has not written `plan.json` yet), so two planners never start in one repository; `500` when the plan could not be written or the planner could not be started.
A refused or failed start leaves no plan folder and no new project folder behind. Starts run one at a time, and a
request the page gave up on while it waited its turn makes nothing (#197).

`GET /api/plans` answers `{ "plans": [...], "starting": [...] }` (#197). `starting` lists each plan whose planner has
not written `plan.json` yet: `{ "id", "idea", "repository": { "path", "name", "isNew" }, "agent", "terminal",
"startedAt" }`, from a `start.json` under ten minutes old. An older, unreadable or oversized `start.json`, or a link in
place of the plan folder or the file, is a failed or foreign start and is left out, never an error for the list.

## Replies (ADR-0013)

Switchboard never writes `plan.json`. Each reply from Simon is one new file in `replies/`:

| `kind` | `target` | `text` | `part` |
|---|---|---|---|
| `answer` | an open or "later" question | the answer, required | `null` |
| `later` | an open question (not one already left for later) | `null` | `null` |
| `notApplicable` | an open or "later" question | the reason, required | `null` |
| `followUpsDone` | `S4`, while the plan waits for it | `null` | `null` |
| `moreFollowUps` | `S4`, while the plan waits for `followUpsDone` | the question Simon wants asked, required | `null` |
| `approve` | the approval the plan waits for | an optional note | `null` |
| `requestChanges` | the approval the plan waits for | the comment, required | `null` |
| `comment` | the approval the plan waits for | the comment, required | `null` (the whole output) or `{ "output", "id" }` (one part of an output that approval is for) |
| `approveBatch` | `A6`, at S11 under workflow `standard` 4 or later | `null` | `null` |

`approveBatch` (BA15, #244) also carries `issues`: 1 to 20 distinct issue numbers, each a whole number from 1 to
999999999, in the order Simon chose. Switchboard writes it only from `POST /api/plans/{id}/batch`, after it read the
board again and saved the batch record (`docs/rules/BA-batch-approval.md`). Under such a workflow A6 is never given by
`approve`, and `/replies` refuses `approveBatch`. Its file name is the decision's, `A6-r<opening revision>.json`.

Each also carries `schemaVersion`, `planId`, `revision`, `at` and `source` (`tab`).

**Approval waits (AR1–AR3).** The planner sets the optional `waitingFor.approvalRevision` to the plan
revision that first waits for this approval. It stays fixed as comments advance the plan revision.
Ending the wait discards it. A revised review opens a new wait with its own revision. Only approval
waits allow this field. It is a nonnegative integer no greater than the plan revision.

Switchboard checks the submitted revision before writing. For comments, approval and requests for changes
on the same approval, both Switchboard and the planner accept revisions from the opening revision through
the current one inclusive. Switchboard writes the opening revision in these replies and uses it for the
decision filename and the check in `done/`. This gives every tab the same decision file for the entire wait.
Other replies and plans without the field still require the current revision. Upgrade Switchboard before
using a planner that writes the new field because older readers refuse unknown fields.

**Acting once (PIX-09).** Before writing, Switchboard reads `plan.json` and refuses the reply when
`replyProblems` finds one: another plan, an old revision ("the plan has moved on: reload it"), an
answered question, a question the plan is not waiting for answers to (its `waitingFor` must be
`answers` for that question's step), or an approval the plan is not waiting for. A reply that acts is then written to
the fixed name `<target>-r<revision>.json` (`A2-r12.json`, `Q-07-r7.json`) with exclusive create, so
a double click, a reload or a second tab finds the file already there and gets "already answered".
Comments may be many: `comment-<at, digits only>-<8 random hex digits>.json`. Each file is written to a
temporary name in `replies/` first and then linked to its final name, so the planner never reads half
a reply.

**What the planner does.** It reads `replies/` in the order of `at`, checks each reply again against
the plan as it now stands, records it in `history` (or a `refused` entry with the reason, when the plan
had moved on), raises `revision`, writes `plan.json` (write a temporary file, then rename), and moves
the reply to `replies/done/`. An answer typed in the planner's terminal is recorded the same way, with
`source: "terminal"`.

**Asking again after a request for changes (RR3, RR11, RR12, RR14 to RR16).** The planner records Simon's `changesRequested`
and ends the wait in the same write: `waitingFor` becomes `null` and the step `working`. It may wait for that approval
again only after recording every output of the step anew (`outputRecorded`, later in `history` than the last
`changesRequested` for it, with a sha256 that differs from that output's recording before each `changesRequested` for
it, so a version Simon asked to change in any earlier round stays refused). The rules read `history`, not the files:
they trust the planner's writer to record the sha256 of what it wrote. Otherwise the plan rules
refuse the plan: "<A> waits again after Simon asked for changes, but no output of <S> was recorded since". An
`outputRecorded` entry naming an id that is not an output of its `target` step is refused: "history[<i>]:
outputRecorded names <id>, which is not an output of <S>". "Later" is the order of `history`, never the `at` times.

**More follow-up questions.** While the plan waits for `followUpsDone`, Simon can answer instead
with `moreFollowUps` and the question he wants asked. It shares the file name `S4-r<revision>.json`
with `followUpsDone`, so only one of the two is given for a revision. The planner records it
(`moreFollowUps` in `history`), ends the wait, so S4 is `working` again, and asks the question.

**Sending from the Plan tab (#171).** `POST /api/plans/{id}/replies` takes
`{ "revision", "replies": [{ "kind", "target", "text", "part"? }] }`: at most 64 replies, answers, "later", "not
applicable", "follow-ups done", "more follow-ups", and for the approval the plan waits for, "approve", "request
changes" and comments. Approvals are given only in the Plan tab (Simon, 2026-12-17). A send holds at most one decision
(`approve` or `requestChanges`) and any number of comments, all for that approval, never mixed with answers; only a
comment carries a `part`. A send's comments are stamped a millisecond before its decision, so the planner, reading
by `at`, reads them at the revision they were written for. Every reply is checked against
`plan.json` as read in the same request before any file is written, with the same rules and sentences as
`replyProblems` (shared cases in `test/fixtures/plan/reply-cases.json`), so a send is written whole or not at all.
Texts are at most 4,000 characters, without control characters other than line breaks and tabs. A refusal is
`{ "error" }` (400, 404 or 409). The answer is `201 { "sent", "notice": "sent" | "waiting" }`, or
`202 { "sent", "notice": "plannerEnded", "message" }` when the planner's terminal has ended (the replies stay), or
`202 { "sent", "notice": "plannerUnknown", "message" }` when Switchboard has recorded no planner for the plan.

**Telling the planner.** After writing a reply that acts, Switchboard sends the planner's own
Switchboard-owned session the fixed line `Simon replied in the Plan tab. Read the plan state file.`,
only when it waits for input, and never anything else (ADR-0011). The planner's session is the plan's recorded planner, from Switchboard's own planner
record (below), written when it started the plan or when Simon connected it. Nothing in the plan folder, which the agent
writes (`plan.json`'s `planner.terminal`, `start.json`, their times), is ever used to choose it. A plan with no recorded planner gets nothing typed
(`plannerUnknown`). Its agent waits
for input when its turn has finished, with no tool running: never at a permission prompt or in a question dialog,
where Enter would pick an answer. A planner that is not waiting, or that could not be typed into, gets the line once
it waits, one notice at a time, however many sends arrived meanwhile, since it reads every reply. Saved answers are
always answered as saved (201 or 202), whatever happens to the notice. After typing the line, Switchboard types it into that
planner again only after a session update newer than the line. `GET /api/plans` gives each plan `sent`: the
questions (or `S4`, or the approval) with a reply file still in `replies/`, saved and not yet read, whatever its
revision; the Plan tab never offers them again, and a send for one is refused (409). Comments are never held back
by it.

## Connecting a plan's planner (Simon, 2026-12-17)

Switchboard keeps its own planner record for each plan, `<state>/planners/<id>.json`
(`{ "schemaVersion": 1, "terminal", "connectedAt", "source": "start" | "connect" }`, 0600, folder 0700), outside the
plan folder the agent writes in. It writes one when it starts a plan; Archive moves it to
`<state>/archive/planners/<id>.json`, Restore moves it back, Delete removes it, and a new plan never takes an id that
still has one. A plan started by hand has none: `POST /api/plans/{id}/planner` with exactly `{ "terminal" }` (at
most 1 KiB, the id at most 64 characters) records which of Switchboard's running terminals is its planner. The terminal must be in Switchboard's
own list now; a connect is refused (409) while the plan's recorded planner runs, or when the terminal is already
another listed or archived plan's recorded planner. Answers saved and not yet read are announced at once. The answer is 204, or
`{ "error" }` (400, 404, 409, 500 or 503). Plans started before planner records existed offer Connect once.
`GET /api/plans` gives each plan `plannerTerminal`: its recorded planner, even when ended, or null. Rules CP1–CP18
in `docs/rules/CP-connect-planner.md`.

## Archiving and deleting plans (Simon, 2026-12-16)

`POST /api/plans/{id}/archive` moves `<state>/plans/<id>` to `<state>/archive/plans/<id>`;
`POST /api/plans/archived/{id}/restore` moves it back, refused with 409 when a plan with that id is listed.
`DELETE /api/plans/{id}` and `DELETE /api/plans/archived/{id}` remove the plan folder (a plan still starting too):
links inside it are removed as links, and the project folder is never touched. Archiving or deleting first ends the
plan's recorded planner if it still runs, after every check that could refuse the
change, so nothing writes to the plan afterwards. Both are refused with 409 while the plan is still starting (a private source:start record under a
minute old, no plan.json, its terminal not listed yet; future timestamps do not count). A new plan never takes an archived plan's id, and an archive
folder that is a link is never used. Sends, archives, restores and deletes of one plan run one at a time. An id that is not a plan of Switchboard's own, or a folder that is a link,
is 404. `GET /api/plans` also answers `archived: [{ "id", "idea", "plannerTerminal" }]`, the idea masked.
The archived planner identity comes only from its archived private record and is null when unknown; a listed
record with the same id is never used. Archived Delete shows the same unknown-planner warning as listed cards.

## Writing outside the repository

The planner writes in its plan folder, outside its repository. Switchboard starts it with that folder
added as a working directory:

- **Claude Code:** `--add-dir <state>/plans/<plan-id>`. Checked on 2026-12-14 with Claude Code 2.1.346
  (`claude -p --permission-mode acceptEdits`): without `--add-dir` the write to that folder was refused
  for want of a permission; with it, the write went through like a write inside the repository. So
  the plan folder asks for exactly the permissions the repository does, and no more.
- **Codex:** `--add-dir <DIR>` ("Additional directories that should be writable alongside the primary
  workspace", codex-cli 0.177.4 `--help`). Not yet tried live; the Codex planner comes in PL5 (D-02).

## Fixtures

Added with the second part of SWB-085, together with `.github/scripts/plan-contracts.mjs`.
`test/fixtures/plan/` (see its README): three good plans (answering questions, waiting for A2,
building with a board copy), a hostile but valid plan, and bad files each refused for one reason.
`.github/scripts/plan-contracts.test.mjs` checks them all on every commit, and checks that
`workflows/standard-1.json` is the workflow in `docs/plan/PRD.md`, word for word.

## Planner-record storage

Switchboard now also writes `<state>/planners/<id>.json` when it starts a plan. The record contains
`schemaVersion: 1`, the terminal ID, `connectedAt` in UTC and `source: "start"`. Files are private (0600), in a private
folder (0700), and are written through a temporary file and rename. Archive and restore move the record between
`planners/` and `archive/planners/`; deletion removes the corresponding record. New starts reserve IDs with records
in either location. Linked record paths are never followed, and record moves never overwrite a destination.

The connection endpoint, record-based selection and panel now ship together. Older plans need connecting once; an unknown planner is never inferred from agent-written files. See `PF-planner-record-foundation.md` and `CP-connect-planner.md` in `docs/rules/` for the tested lifecycle and connection rules.
