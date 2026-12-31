# BS: the batch starter (ADR-0018, #244)

Simon approves a batch of ready issues at A6 in the Plan tab. Switchboard then starts each one in his order, as soon as
fewer than 2 runs are going, with the same checks and the same Agent in Chief as a single start (FR). These rules cover
the starter: the batch record, when and how it starts an issue, and what stops it. How Simon approves a batch, takes an
issue out and resumes a paused batch in the Plan tab, and the A6 reply format, are the A6 picker's rules
(`BA-batch-approval.md` and `BM-batch-changes.md`, format agreed with plan mode on #244). Only the A6 approval
(BA18) creates a batch record.

Decided by Simon on 2026-12-26 (#244): an issue that is no longer ready is skipped and a fault pauses the batch; a batch
survives a restart and resumes on its own; single and batch starts share the slots first come, first served. After three
review rounds he chose simpler rules: nothing is held in memory to be written later, nothing is removed on the starter's
own judgement, and when in doubt the starter waits rather than acts.

**Checkpoint:** none for Simon in this slice; it is checked by its tests. His test comes with the A6 picker: approve
two or three ready issues at A6, see the first two start, close one terminal, and see the next start within a minute.

## The batch record

- BS1 A batch is one file, `<state>/factory/batches/<name>.json`, private to Simon (folder `0700`, file `0600`), with
  `<name>` = `<plan id>-A6-r<approval revision>`. Only Switchboard writes it, and only through the A6 picker's approval
  (created new, or over a file of that name that BS19 does not count; its later changes, a removal or a resume, follow
  BS4 too) and the starter (BS6 to BS14). Nothing in a plan folder, which agents write, ever creates or changes a batch,
  and a reply file there never starts one that Switchboard did not record: it can only stop one (BS19). Agents run as
  Simon's own user, so these files guard against mistakes, not against an agent set on harm. When the starter writes a
  record it takes the group and other permissions off the folder and the file; it never adds any.
- BS2 Its fields: `schemaVersion` 1, `name` (its own file name without `.json`), `plan` (the plan id), `repository`
  (`owner/name`, passing FB19), `approvedAt`, `paused` (null, or exactly `{ "at", "reason" }`), and `issues`: 1 to 20
  entries in Simon's order, each exactly `{ "issue": N, "state", "at", "reason", "terminal" }`, every issue once.
  `state` is `waiting`, `starting`, `started`, `skipped`, `failed` or `removed`; every `at` is a time; `reason` is the
  sentence that says why for `skipped`, `failed` and `removed`, else null; `terminal` is the run's terminal id for
  `starting` and `started`, may be one for `failed`, and is null otherwise.
- BS3 A record that is over 64 KiB, not JSON, refused by BS2, whose `name` is not its file name, or whose `name` is not
  its `plan` followed by `-A6-r<digits>`, is **refused**: it is never changed, and it is reported once in Switchboard's
  log by file name. While any record is refused, no batch starts anything, since the refused one may hold issues that
  already started (BS11). Settling (BS6) still runs.
- BS4 Every change, by the starter or the A6 picker, is made inside FR6's start lock (BS7), on the record read again
  there, and changes only the entry or the `paused` it is about, so a change Simon made meanwhile (a removal, a resume)
  is never undone. It is written whole: a temporary file in the same folder, then a rename over the record. A change is
  saved once its rename is done, and a record over 64 KiB is never written (each `reason` keeps its first 500
  characters), so the starter never writes a record it would refuse (BS3). A change that cannot be written is lost, and
  nothing more is done for that batch in that round, whether it was a settling, a skip or a mark. Nothing is kept in
  memory to be written later.
- BS5 A batch is **finished** when no issue is `waiting` or `starting` and no issue this Switchboard started is still in
  its first 60 seconds (BS12). A finished record is kept (the Plan tab shows it and S12 may read it) and none of its
  issues is started again, but it is still read for BS11's check across batches.

## When the starter acts

- BS6 The starter runs in the background every 10 seconds, and once soon after Switchboard starts, so a batch carries on
  after a restart (Simon, 2026-12-26). A round with no unfinished batch lists no terminals and reads nothing from
  GitHub. Otherwise it lists the terminals (the listing Sessions already makes); when that fails, the round changes
  nothing. Then it **settles** every unfinished batch, paused or not and however many runs are going: a `starting` issue
  no start of this process is under way for becomes `started` when its terminal is listed or its run record (FR8) is
  there, since then its terminal did start, and a restart or its own end has closed it (Simon, 2026-12-26); otherwise it
  becomes `failed`, "Its Agent in Chief did not start, or ended at once.", with the batch paused (BS10). Such a settled
  `started` keeps its `at` and is not watched (BS12); a `started` issue that ended early fails as BS12 says. Starts
  follow, for batches that are not paused, only while fewer than 2 runs go.
- BS7 It takes FR6's start lock for each start, the same one a single start and a board read take (one lock shared by
  all three, so a board read never removes the run record of a batch start whose terminal is not listed yet), so a
  single start and a batch start are never counted at once; whichever asks first gets the slot (Simon, 2026-12-26). It
  lists the terminals and counts the runs again inside the lock for every start, so no start makes a third run, however
  many batches wait. A single start that comes second is refused with FR5's words.
- BS8 Batches go oldest `approvedAt` first, and within a batch in Simon's order. At most one issue starts per batch per
  round, and one start at a time over all batches. Within a batch an issue starts only once every issue before it is
  past `waiting`, so his order holds.

## Starting an issue

- BS9 Each start first counts the going runs again, and with 2 going it checks nothing and skips nothing. Then it checks
  again, at that moment and inside the lock, everything a single start checks: the issue is an open issue of the batch's
  repository and Ready on a board read for that start alone, never one read for an earlier start or skip (FR3), the
  board is not cut short (FB17), a known folder exists (FR4), and the issue has no going run (FR5). Then, in this order:
  the record, read again just before, marks it `starting` with a new terminal id, unless the issue is no longer
  `waiting` or the batch is paused there, when nothing starts; the run record is written (FR8); the terminal starts with
  FR7's fixed first message, nothing else; the issue becomes `started`. When the `starting` mark cannot be written,
  nothing starts.
- BS10 Each issue starts at most once from a batch: an issue that is past `waiting` is never started from it again, by
  any round, after a restart, or after a resume. A `starting` issue left behind (a crash, or a `started` mark that could
  not be written) is settled by the listing (BS6) and never started again; its terminal, if listed, is left to Simon.
  Its run record is never removed as ended (FR9), by a board read, a single start or the starter, while a batch shows it
  `starting`, or while a batch record cannot be read, so a restart is settled as Simon decided.
- BS11 **Skipped, and the batch goes on** (Simon, 2026-12-26): an issue that is no longer open in the repository, is not
  Ready, has a going run, or whose repository has no known folder is `skipped`, with FR3's, FR4's or FR5's sentence as
  its `reason`; so is one already `starting` or `started` in another batch of the same repository (compared without
  letter case, as FR4): "#N was already started from another batch." An issue starts at most once over all batches, so a
  later approval never starts again what an earlier one did (FR10). An issue that `failed` in an earlier batch may start
  again when Simon approves it in a later one (Simon, 2026-12-26). When another record of the folder cannot be read at
  that moment, the starter cannot tell, so it starts and skips nothing for the batch that round. The next issue may
  start in the same round.
- BS12 **A fault pauses the whole batch** (Simon, 2026-12-26). A fault is: an error while writing the run record
  (nothing starts) or any error starting the terminal, a cancelled one included unless Switchboard is stopping (FR8's
  undo runs), when the issue becomes `failed`, "The Agent in Chief could not be started: <reason>"; a `starting` issue
  with neither a listed terminal nor a run record (BS6); or a `started` issue this Switchboard started itself, since it
  last started, whose terminal is seen missing at a round no later than 60 seconds after its `at`, when it becomes
  `failed`, "Its Agent in Chief ended within a minute.". A terminal missing first at a later round, or after a restart
  (a Mac restart ends every terminal), is a normal end. `paused` gets the time and the same reason, and nothing more
  starts from that batch until Simon resumes it in the Plan tab. A `failed` issue is never started again from the batch;
  resuming goes on with the next one.
- BS13 A board that cannot be read (FB21), or is cut short (FB17), skips nothing and consumes nothing: the issue stays
  `waiting` and the starter tries again no sooner than 60 seconds later. After 5 such reads in a row for one batch
  (rounds held back by the 60 seconds do not count, and a board read well sets the count back to 0), that batch is
  paused with the last reason, and once that pause is written its count starts again from 0, so a resumed batch gets 5
  reads again. Other batches are not held up by it beyond that round's turn, nor by an error listing terminals or
  reading files for it, which ends only its turn. The count and the 60 seconds are kept in memory only, so after a
  restart they start again from 0.
- BS14 A batch whose plan is not listed (archived, deleted, or not yet read) starts nothing while it is not, and no
  issue of it is removed. It is still settled (BS6), since settling only records what has already happened. A plan that
  cannot be read for a while (`unreadable`) is still listed and its batch goes on.

## Boundaries

- BS15 The only values that reach a command line are the record's repository, after FB19, and the issue number, as FR2
  allows (FB20). The plan id and the record name are used only as a file name after the plan id pattern
  (`^[a-z0-9][a-z0-9-]{0,63}$`) and the `-A6-r<digits>` suffix are checked; anything else in the folder, and any entry
  that is a link or a folder, is ignored. An entry of no size (an empty file, a pipe, a device) is refused without being
  opened, so reading it can never block.
- BS16 The starter never approves, types into or stops a run it did not just fail to start (FR8), and never starts
  sub-agents. Every Agent in Chief it starts still asks Simon first and waits for his approval of every launch (ADR-0018
  point 3).
- BS17 Two Switchboard processes on one state folder never start an issue twice. A round runs only while it holds
  `<state>/factory/batches.lock`, opened for exclusive use; a process that cannot take it skips the round. (FR6's lock
  covers one process only, so a single start in a second process may still take a slot first: two processes are not
  supported, but they never start an issue twice from a batch.)
- BS18 macOS and Linux only, as FR. The starter never throws out of its round: a failure is logged without values from
  GitHub or the plan and the next round runs.
- BS19 A record counts only while its A6 reply is there: `A6-r<revision>.json` in the plan's `replies/` or
  `replies/done/` (`<state>/plans/<plan>`, never a link, and a regular file that is not empty, so reading it can never
  block), of kind `approveBatch`, for that plan and revision, with the record's issues in the record's order. A record
  without it, because A6 was answered another way, its reply was taken away, or because the plan was archived or
  deleted, is not a batch: the starter starts nothing new from it, its `waiting` issues are free again (BA5, BA17,
  FR16), and it is not listed (BA20, BA21). It still counts for what already happened: its `starting` issues are settled
  (BS6) and still held, and its `starting` and `started` issues are still seen by BS11, so nothing is started twice. A
  record that cannot be read is still refused (BS3).
- BS20 Every record the starter or the approval writes or takes away tells open pages its plan changed, so the plan's
  card shows its batch (BA21) without a reload.

## Out of scope

The A6 approval itself, the Plan tab's batch view, taking an issue out and resuming (slice 3b); a limit above 2; Codex
as the Agent in Chief; anything after the Agent in Chief starts.
