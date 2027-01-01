# BA: approving a batch at A6 in the Plan tab (ADR-0018, #244)

Part 1 of slice 3b. Simon chooses ready issues at A6 in the Plan tab, puts them in his order and approves them; the
batch starter (BS) then starts them. This part also shows the batch and its progress in the Plan tab. Taking an issue
out, resuming a paused batch and the Factory board's batch label are part 2 (`BM-batch-changes.md`).

Format agreed with plan mode on #244 (2026-12-26): a new reply kind `approveBatch`, for A6 only; the A6 wait names
`outputs: ["backlog"]`; the picker is offered only on workflow `standard` version 4 or later. Plan mode owns the S11
and A6 wording, the workflow and the planner's reader; Switchboard owns the picker, the shared reply contract and its
fixtures, and the batch record. The words **board**, **Ready**, **start** and **run** mean what they mean in FB and FR.

**Checkpoint (Simon's test of part 1).** On main, in his own Switchboard, with a demo plan waiting at A6 (BA27): choose three Ready
issues, put them in an order, approve. See the batch view show the first two starting and the third waiting, and two
Agents in Chief in Sessions, each asking about its issue. Quit one; within a minute the third starts and the view says
so. Also: request changes at A6 and see that nothing starts.

## When the picker is offered

- BA1 A plan waits for A6 when `waitingFor` is `{ "approval": "A6", ... }` with step S11 `waitingForSimon`, its
  workflow copy can be read, and that workflow is named `standard` with a `version` of 4 or more and lists approval A6
  for step S11. Only then does its row say "Choose the issues to build." with a button "Choose issues for A6". The
  wait's `outputs` are not read: the picker works from the board as it is now (plan mode, #244).
- BA2 A plan waiting for A6 under any other workflow (an older `standard`, another name, or a copy that cannot be read)
  says "This approval cannot be given here yet." as APU1 does, with no button, so an older planner never gets a reply
  kind it would refuse. Plain `approve` is never offered or accepted for A6 under version 4 or later; under an older
  version A6 stays as it is today.
- BA3 A plan without a repository name (OIF1) that waits for A6 says "This plan has no repository, so A6 cannot be
  given here." and has no button.

## The picker

- BA4 The view opens in place of the list, as the stack review does (APU1), with its heading "A6: choose the issues to
  build" focused. It reads the plan's repository board (FB18) as it opens and shows "Reading the issues of owner/name…"
  until the read ends. A failed read shows the board's own failure (FB21) with "Try again" and "Back to plans", and
  nothing can be approved.
- BA5 It lists the board's **Ready** issues only, in the board's order, each with its number, title and priority as
  plain text (FB10), and a checkbox named "Build #N". Below them one line counts the rest: "4 other open issues are not
  Ready." An issue already `waiting` or `starting` in an unfinished batch of the same repository is shown unchecked and
  unavailable, with "Already waiting in a batch." A board with no Ready issue says "owner/name has no Ready issue." and
  nothing can be approved.
- BA6 A board cut short (FB17) or a repository with no known folder (FR12) shows the board's own note, and nothing can
  be approved, since issues past the first 200 cannot be checked and no Agent in Chief could start without a folder.
- BA7 **Build order.** Each issue checked is added to the end of a numbered list, "Build order", and unchecking it takes
  it out. Each entry has "Move up" and "Move down" buttons, named with its number ("Move #14 up"), unavailable at the
  ends. Moving keeps focus on the button pressed, or on the other one when it reaches an end, and the change is read out
  ("#14 is now 1st of 3."). There is no dragging and no keyboard shortcut.
- BA8 At most 20 issues: with 20 checked, every other checkbox is unavailable and says "A batch holds at most 20
  issues."
- BA9 Above the order, the view says how a batch runs, in words: "Switchboard starts these in this order, at most 2 at
  a time. Each Agent in Chief asks you about its issue first."

## Deciding

- BA10 "Approve A6" is unavailable until at least one issue is checked. Pressed, it asks in a dialog: "Approve 3
  issues for building?" with the order as a numbered list (number and title) and "Each starts as soon as fewer than 2
  runs are going.", with "Approve" and "Cancel". Approve sends one `approveBatch` reply with the issues in the order
  shown and the revision the picker was opened at.
- BA11 "Request changes" and comments work as for any other approval (APU8, APB7 to APB9): a request for changes ends
  nothing but the decision, and starts nothing.
- BA12 While the approval is sending, every control of the view is unavailable and the dialog cannot be closed (APU9).
  When it is saved, the view says "A6 is approved. Switchboard is starting the first issues." and shows the batch view
  (BA20) in its place.
- BA13 A refusal is shown next to the buttons in the server's words, and the order Simon made is kept so he can change
  it and try again. An issue the server found no longer Ready is named: "#14 is no longer Ready. Read the board again."
  with "Read the board again", which reads the board and keeps the order of the issues still Ready.
- BA14 Changes underneath follow APU12 and APU19: when the plan no longer waits for A6, moves to a new revision, leaves
  the list or cannot be read, an open dialog closes and nothing is sent, with the same sentences ("This plan no longer
  waits for A6."). The order is kept on screen as text marked "Not sent".

## The reply and the batch record (server)

- BA15 A6 is approved by `POST /api/plans/{id}/batch` with exactly `{ "revision", "issues" }`. It is factory code, not
  plan code, because it reads GitHub (BA17) and plan code never does (ADR-0010, ADR-0016, `PlanIsolationTests`). It is
  accepted only while the plan waits for A6 under workflow `standard` version 4 or later (BA1; otherwise "This approval
  cannot be given here yet."), within the approval's revisions (AR1, AR2). Its `issues` are 1 to 20 distinct whole
  numbers from 1 to 999999999, as a run start allows (FR2) and a batch record holds (BS3), in Simon's order. It writes
  the reply `approveBatch`, with `text` null and `part` null (BA18). `POST /api/plans/{id}/replies` refuses
  `approveBatch`, and `approve` of an A6 wait under version 4 or later: "A6 is given by choosing the issues to build."
  Request changes and comments on A6 still go there, and every other reply rule stays (APB7 to APB19).
- BA16 `approveBatch` is added to the shared contract: `plan-reply.schema.json`, `replyProblems` in
  `plan-contracts.mjs` and its C# form, with the same sentences, both run against new cases in `reply-cases.json`, and
  `docs/contracts/plan-state.md` (Replies) says it. The planner's copy in custom-skills is plan mode's to update.
- BA17 Before writing anything, under the plan's lock and then FR6's start lock (always in that order; nothing takes
  them the other way round), the server reads the plan's repository board again, for this approval alone, and refuses
  the whole approval unless every issue is an open Ready issue of it, the board is not cut short, the repository has a
  known folder, and no issue is `waiting` or `starting` in an unfinished batch of that repository. A batch record that
  cannot be read refuses the approval ("A batch of this repository cannot be read, so A6 cannot be given now."), as BS11
  refuses to start. The first problem is named in the refusal.
- BA18 Then, still holding both locks: the batch record (BS1, BS2) is created new, every issue `waiting`, `approvedAt`
  now, and `paused` with the reason "Switchboard did not finish saving this approval."; then the reply
  `A6-r<opening revision>.json` is created new (APB10, AR3); then the record is saved again with `paused` null; then
  the planner is told with the fixed notice line (APB12). When the reply cannot be created, the record is removed and
  the approval answers as APB10 or APB18 does. When the record cannot be saved again, A6 stays answered and the batch
  stays paused (BS3): "A6 is saved, but its batch could not be started. It stays paused." Because the record is paused
  until its reply exists, and both are written inside the start lock, no starter starts a batch whose reply is missing,
  even when Switchboard stops between the two files. When the record's name is taken although no reply for this A6 was found (what an
  approval interrupted between the two files leaves), the record is taken away and the approval goes on, as long as
  every issue in it is still `waiting`; otherwise nothing is written: "A6 is already answered."
- BA19 The plan state is never written by Switchboard, and nothing in the plan folder creates a batch (BS1): a reply
  file put there by anything else starts nothing.

## The batch view

- BA20 `GET /api/plans/{id}/batches` answers the plan's batch records, newest `approvedAt` first, each as `{ name,
  approvedAt, paused, issues: [{ issue, title, state, reason }] }`; a record that is refused (BS3) is listed as `{ name,
  unreadable: true }` and nothing else. Titles come from the last board read the server made for that repository, or
  are null. Every string goes through the secret mask. A batches folder that cannot be listed answers 503 "Could not
  read the batches."; it never breaks the plan list, the plan event or the board read (the card shows no batch, the
  board holds no issue), and it refuses an approval as an unreadable record does (BA17).
- BA21 A plan with at least one batch shows "Show batches" on its card, and its row sums up the newest: "Batch of 3: 1
  started, 2 waiting" (or "paused" with the reason when it is paused).
- BA22 The view lists each issue in Simon's order with its place and its state in words: "Waiting", "Starting",
  "Started", "Skipped: <reason>", "Could not start: <reason>" (`failed`) and "Taken out: <reason>" (`removed`). A paused
  batch says, above the list, "Paused: <reason>. Nothing more starts from this batch." A finished batch says "Finished."
  A record that cannot be read says "This batch cannot be read, so no batch starts anything until it is fixed." (BS3).
- BA23 The view reads the batches as it opens, again every 10 seconds while it is shown, and on "Refresh"; a read under
  way is never overlapped. A failed read keeps what was shown and says "Could not read the batches. Showing the last
  read." A changed state is read out once, politely.
- BA24 The view only reads: it approves, starts, stops and changes nothing (part 2 adds Take out and Resume).

## Boundaries (checklist a to f)

- BA25 (a) Everything is checked before any side effect (BA15, BA17); the batch read and the picker's board read write
  nothing. (b) Issue numbers are JSON integers and become a file's data or FR2's argument only; the plan id and the
  revision are the only parts of a file name and match their patterns. (c) Limits: 20 issues, reply 16 KiB, record
  64 KiB (BS4), request body 256 KiB. (d) Same on macOS and Linux; Windows answers 501 as every plan endpoint does; no
  shortcut is added. (e) A failed approval removes only what it created (BA18). (f) Two approvals at once, or an
  approval and a starter round, are serialised by the plan's lock and the start lock; a double click or a second tab
  gets "A6 is already answered.".
- BA26 The page's views follow APU6, APU11 and APU16: readable from 1,024 pixels wide, the tab's own colours in light
  and dark mode, every control a native button or checkbox reachable by Tab, dialogs keep focus inside, Escape cancels
  unless sending, and closing returns focus to the button that opened it.

## Trying it

- BA27 `node scripts/demo-a6-plan.mjs [--state <folder>] --repository owner/name --folder <clone>` writes a demo
  plan waiting at A6, and a workflow copy `standard-999` that says it is a demo, into that state folder:
  `~/.switchboard` when `--state` is not given, so Simon can try the picker in his own Switchboard on main. The
  copy is version 999 so it never takes the place of plan mode's real `standard-4`. It refuses a folder that already
  holds a `_workflows/standard-999.json` it did not write, or an `a6-demo` plan. It writes nothing else, and runs
  nothing.
