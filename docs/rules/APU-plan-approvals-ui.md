# APU: approving the stack review in the Plan tab, UI (Simon, 2026-12-17)

Simon, 2026-12-17: "Plan tab first, no more terminal approvals." This slice lets Simon read the stack review for A1 in
the Plan tab and approve it or request changes. Comments on one row or on the whole review follow in the next slice.
Server side: `docs/rules/APB-plan-approvals-backend.md` (`GET /api/plans/{id}/outputs/{output}`, replies `approve` and
`requestChanges`).

## Opening the review

- APU1 A plan waiting for an approval that names exactly one output, a stack review, says "Approve it here." in its row, with a
  button "Review A1" (its own approval id) that opens the review in place of the list, as answering questions does. A
  plan waiting for the S6 document follows PRD3. A plan waiting for another unsupported approval says "This approval cannot be given here yet.", has no Review button, and still
  leads to its planner in Sessions, so nothing is approved here unseen (Simon, 2026-12-17).
- APU2 The review is read from the server when it opens. While it loads the view says "Loading the stack review…"; a
  refusal shows the server's sentence as it is, with "Back to plans". Nothing is shown from a review the server refused. A view that fails to
  render shows its own error with "Back to plans" and never takes down the Plan tab (Simon, 2026-12-17).

## The review

- APU3 At the top: the approval and what it is for (from the workflow), and the standard the review was made against:
  its file, section and the date it was read.
- APU4 One comparison per layer in review order (PSR1), with its label, standard, recommended technology,
  recommendation and any ADR title. Expand its details to see the reason, with the questions it is based on; the
  alternatives, each with what speaks for and against it; and the facts checked for that layer, each with its source and
  the date it was checked. Standard changes the review proposes are listed after the rows.
- APU5 Every string from the review is shown as text, never as markup: a source is shown as its text and is never a link,
  and the hostile sample review is shown with its markup visible and no element made from it.
- APU6 The table stays readable from 1,024 pixels wide: wide content scrolls inside the review, never the whole page, and
  it uses the tab's own colours, so dark mode and light mode both work.

## Deciding

- APU7 "Approve A1" asks first, in a dialog: "Approve the stack review? The planner then goes on with the next step."
  with "Approve" and "Cancel". Approve sends one `approve` reply for the revision Simon was shown.
- APU8 "Request changes" opens a comment box (required, at most 4,000 characters, with a counter). Its "Send" stays
  unavailable while the comment is empty or too long, and asks first in a dialog, as Approve does; it sends one
  `requestChanges` reply with the comment.
- APU9 A decision is sent once: while it is sending both buttons are unavailable and the dialog cannot be closed. After
  it is saved the view says what happened (told the planner now, once it waits, or saved for a planner that has ended),
  with "Back to plans", and keeps saying so when the plan's next read lists the decision as sent; the plan's row says
  the decision is sent and not yet read. A read during or after this view's own send never counts as "sent from
  elsewhere", and when the planner then moves on the view keeps its confirmation (Simon, 2026-12-17).
- APU10 A refusal (the plan moved on, the decision already sent) is shown next to the buttons as the server words it, and
  a comment typed is kept.

## Dialogs, keys and changes underneath

- APU11 Opening the review moves focus to its heading. In a dialog focus starts on its confirming button, Tab and
  Shift+Tab stay inside it, Escape cancels it unless it is sending, and closing it returns focus to the button that
  opened it. While a dialog is open nothing behind it can be reached, by pointer or keyboard.
- APU12 When the plan no longer waits for that approval (the planner moved on, or it was given in another tab) while the
  review is open, with or without a dialog, an open dialog closes, nothing is sent, the buttons go, and the view says
  "This plan no longer waits for A1." with "Back to plans". When a decision on A1 is sent from elsewhere (another tab or
  window) while the review is open, the same happens and the view says "A decision on A1 is already sent." A comment
  typed and not sent stays on screen as text marked "Not sent", so Simon can copy it (Simon, 2026-12-17). The same
  happens when the plan leaves the list (archived or deleted elsewhere: "This plan is no longer there.") or cannot be
  read ("This plan cannot be read right now.") (Simon, 2026-12-17). A read that changes nothing leaves the view as it is.
- APU19 When the plan moves to a new revision while it still waits for A1 (the planner recorded something), an open
  dialog closes, nothing is sent, the review is read again, and the view says "The planner updated the plan. This is the
  review as it is now." A comment typed is kept in its box (Simon, 2026-12-17). If that read is refused, the
  last review and the comment stay, the refusal is shown beside them with "Read again", and nothing can be sent until a read succeeds
  (Simon, 2026-12-17).

## Boundaries (checklist a to f)

- APU13 (a) Nothing is sent before Simon confirms in the dialog; the revision sent is the one the
  server read the review at (APB20; Simon, 2026-12-17).
- APU14 (b) The comment is sent as typed, as JSON data; the counter counts characters as the server does (4,000).
- APU15 (c) The view shows a review of any size the server serves (up to 1 MiB) without freezing the tab: 9 rows, up to
  100 facts and 20 standard changes.
- APU16 (d) No new keyboard shortcuts; every action is a button reachable by Tab, the same on macOS and Linux.
- APU17 (e) A failed send leaves the view as it was, the comment kept, so Simon can try again.
- APU18 (f) A double click sends once; a second tab is refused by the server ("already sent") and shows that sentence.
