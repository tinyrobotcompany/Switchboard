# RR: a recorded output is in the plan's history

Simon, 2026-12-17: "yes, do the review-recorded history entry first". After Simon asks for changes, the planner may wait
for the approval again only on an output recorded since, and that fact lives in `plan.json`, saved in one write, never
in a file beside it (custom-skills #60, its local reviews of 6e9fbf3 and 499bbbf).

## The contract

- RR1 `plan-state.schema.json` adds the history kind `outputRecorded`: the planner recorded an output (or recorded it
  again). Every other history field keeps its meaning; nothing else in the schema changes.
- RR2 An `outputRecorded` entry is `by: planner`, `source: planner`, and its `text` is
  `<output id> sha256 <64 lowercase hex digits>`: the output's id and the sha256 of its file as recorded. The plan rules
  refuse any other shape: "history[<i>]: outputRecorded needs by planner, source planner, a step as target and
  \"<output id> sha256 <64 lowercase hex>\" as text".
- RR11 The output it names is one of the plan's `outputs`, and its `target` is that output's own `step` (so never a step
  the workflow does not have). Otherwise: "history[<i>]: outputRecorded names <id>, which is not an output of <target>".
  RR2 is checked first; an entry that fails RR2 is not checked for RR11.
- RR3 While the plan waits for an approval that Simon has asked to change (a `changesRequested` entry with that
  approval as `target`), every output in `waitingFor.outputs` must have a sound `outputRecorded` entry after the last
  such `changesRequested`, with a sha256 that differs from that output's last recording before it (if it had one).
  Otherwise the plan rules refuse it, once: "<A> waits again after Simon asked for changes, but no output of <S> was
  recorded since".
- RR4 "After" is the order of the `history` array, which is only ever added to; never the `at` times, which come from
  different clocks (the Plan tab's and the planner's).
- RR5 RR3 holds whatever was said in between: comments, refused replies, other steps' recordings, entries that fail RR2
  or RR11, a recording before the request, and a recording with the same sha256 as before the request do not count.
  With several outputs, recording only some of them does not count.
- RR13 What counts is each output's latest recording: it comes after the request and differs from the output's last
  recording before it, so a review changed and then put back is refused. An output with no recording before the request
  has nothing to compare: any recording after it counts. The planner's writer records every output it writes
  (custom-skills #60), so only a plan written before that could be in this case, and none is.
- RR14 A version Simon asked to change in any earlier round stays refused: the latest recording of an output may not
  have the sha256 of that output's last recording before any `changesRequested` for the same approval. Rejecting v0, then
  v1, and waiting again on v0 is refused.
- RR15 Every output of the waiting step counts, not only those listed in `waitingFor.outputs`: a wait that leaves a
  rejected output out of its list is refused all the same.
- RR16 The rules read the history, not the files: a recording says the planner wrote that content, and Switchboard trusts
  the planner's writer for it. Checking a file against its recorded sha256 is a separate change.
- RR12 The planner records Simon's `changesRequested` and ends the wait in the same write: `waitingFor` becomes `null`
  and the step `working`, so a plan is never read in between waiting on a rejected output (RR3 would refuse it).
- RR6 A plan without any `changesRequested` entry, or one not waiting for an approval, is unaffected: every good plan
  fixture of today stays good.

## Both implementations

- RR7 The C# rules (`PlanRules`) and the JavaScript rules (`.github/scripts/plan-contracts.mjs`) give the same answer on
  the same fixtures: a good plan that waits again after a recording, a bad one that waits again without one, a bad one
  whose only recording came before the request, and bad `outputRecorded` entries (wrong `by`, wrong `source`, a target
  that is not a step, a text that is not `<id> sha256 <hex>`, upper-case hex).
- RR8 Switchboard shows a plan the rules refuse as unreadable, as it does today; the Plan tab never offers a decision on it.
  A plan that waits again after a sound recording is read as usual.

## Documentation

- RR9 `docs/contracts/plan-state.md` says in its `history[]` row that recorded outputs are entries too, with RR2's shape,
  and states RR3, RR11 and RR12 with the plan rules.
- RR10 A changeset (minor) says the plan history now records each recorded output, so the planner cannot ask again for
  an approval on an output Simon asked to change without recording a new one.

## Boundary checklist

- Checked before any side effect: these are rules on a plan already read; they write nothing.
- Input that could become an option, path or control character: `text` is matched whole by RR2's pattern; the output
  id is not used as a path here.
- Limits: the history's 5,000 entries and 4,000-character text are unchanged; RR2's text is bounded by the
  output id's own limit (64 characters, `^[a-z0-9][a-z0-9-]{0,63}$`): at most 136 characters.
- Mac and Linux: no file system or shell involved.
- Cleanup and failure: none; a refused plan is shown as unreadable (RR8).
- Two callers at once: the rules are pure functions of the plan; the writer applies them under the plan's lock.

## Out of this PR

- The planner's writer (`plan-state review` appending `outputRecorded`, refusing an unchanged review, and dropping the
  fingerprint file) is custom-skills #60, updated after this merges, with its own PS rules.
