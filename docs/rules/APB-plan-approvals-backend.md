# APB: approvals in the Plan tab, backend (Simon, 2026-12-17)

Simon, 2026-12-17: "Plan tab first, no more terminal approvals." Plan approval points (A1 to A7) are given only in the
Plan tab. This part serves the stack review to the tab and accepts approval replies; the table and buttons follow in
the UI part (APU). Contract: `docs/contracts/stack-review.md`, `docs/contracts/plan-state.md` ("Replies").

## Reading a stack review

- APB1 `GET /api/plans/{id}/outputs/{output}` answers `{ output: { id, title, kind, parts }, review }` for an output
  of kind `stackReview` listed in the plan's `outputs`. An unknown plan or output, an id not matching its pattern, or
  an unsupported output (see PRD2 for S6) answers 404 with a sentence, and nothing else.
- APB2 The file is found only by the output's own `file` name from the checked `plan.json`, never by anything in the
  request, inside the plan folder Switchboard lists. It is opened once by the system's own `open`, never following a
  link and never waiting (`O_NOFOLLOW | O_NONBLOCK`; Simon, 2026-12-17), refused if it is not a plain file, and read
  only through that handle, no further than 1 MiB + 1 byte; a link, a folder, a named pipe or one over 1 MiB answers
  409 "This stack review could not be read." and the reason is logged, never shown. A missing review breaks the plan's own rules ("output
  file ... is missing"), so it answers as every refused plan does: 404 "This plan is no longer there. Reload the page."
  (Simon, 2026-12-17).
- APB3 The review is checked with `stack-review.schema.json`, then, only if the schema accepts it, by
  `StackReviewRules.Problems`, the C# form of `stackReviewProblems` with the same sentences. Both run the same shared
  table of cases (`test/fixtures/plan/stack-review-cases.json`). Any problem answers 409 with the first one; a review
  is never shown in part.
- APB4 Every string in the answer has secrets hidden as in plan reads, except the values the schema fixes to a pattern
  or a list (layer ids, proposals, question ids, dates, the fingerprint).
- APB5 A fact's source whose host is an IP address (`https://10.0.0.1/`, `https://127.0.0.1/`, `https://1.2.3.4/`, or a
  last label of digits only) is refused, in `stackReviewProblems` and `StackReviewRules` alike (the nit left open on #205).
- APB6 The read endpoint needs the session cookie and Switchboard's Host, like every plan read; as a GET it does not
  check Origin and sends no CORS headers.
- APB20 The read answers with the plan's `revision` too, read before and again after the review file; when they differ
  it answers 409 "The plan changed while it was read. Try again." The Plan tab sends that revision with a decision. The
  planner changes the review only after reading a decision on it, then records a new revision; a second decision for a
  decided revision is refused (APB10), so no decision acts on a review that changed under the same revision. The planner
  keeps this (it never rewrites the review on comments alone); the server does not enforce it, see #210 (Simon,
  2026-12-17).

## Approval replies

- APB7 `POST /api/plans/{id}/replies` accepts `approve`, `requestChanges` and `comment` for the approval the plan waits
  for, with the same rules and sentences as `replyProblems`: another approval, or a plan not waiting for one, is
  refused. `approve` may carry a note; `requestChanges` and `comment` need text; text is at most 4,000 characters.
- APB8 A comment's `part` is `null` (the whole output) or `{ output, id }` naming an output that approval is for and one
  of its parts; anything else is refused. Answers, approve and request changes never carry a part.
- APB9 One send holds at most one decision (`approve` or `requestChanges`) and any number of comments, all for the same
  approval, within the existing limit of 64 replies; a send that mixes an approval with answers, or holds two
  decisions, is refused whole.
- APB10 A decision is written once, as `<approval>-r<revision>.json` by exclusive create, so a double click, a reload or
  a second tab gets "already answered", and approve and request changes can never both act on one revision. Each
  comment is written as `comment-<at, digits only>-<8 random hex digits>.json`, so many can be sent.
- APB11 A decision the planner has not read yet is never sent again for that approval ("A1 is already sent: the planner
  has not read it yet"); comments are not held back by it.
- APB12 After a send, the planner is told with the existing fixed notice line, as for answers.
- APB13 The docs say it: `plan-state.md` (Replies, and the read endpoint), and the Plan PRD's WF-05 and PUI-04 say
  approvals are given only in the Plan tab (Simon, 2026-12-17).

## Boundaries (checklist a to f)

- APB14 (a) Everything is checked before any side effect: the plan, the revision, the waiting approval, every reply and
  every part, under the plan's lock, before the first file is written; the read endpoint writes nothing.
- APB15 (b) The output id and part ids from the request must match their contract patterns and name entries in the
  plan; they never become a path. The file name comes from `plan.json`, whose schema allows only a plain name. Text is
  stored as JSON data, never passed to a shell or a terminal.
- APB16 (c) Limits on every path: review 1 MiB, reply file 16 KiB, text 4,000 characters, 64 replies a send, request
  body 256 KiB, as today.
- APB17 (d) The same on macOS and Linux: names are lower case by pattern and compared exactly; Windows answers 501 as
  every plan endpoint does.
- APB18 (e) A failed send removes only the files it made (as today); a read that fails leaves nothing behind.
- APB19 (f) Two sends at once are serialised by the plan's lock; a file swapped after its check is still read through
  the one handle opened, within its limit.

## Trust boundary (Simon, 2026-12-17)

Switchboard defends against any content in a plan folder: every file is checked by its schema and rules, read within
its limit, masked, and shown only as text. It does not defend against the user's own processes (the planner runs as
the same user) changing the plan folder while Switchboard reads or writes it. Two gaps follow from that, accepted and
recorded in the PR rather than closed:

- A plan folder swapped for a link between the plan's check and the review's open is followed (only the file itself is
  opened with `O_NOFOLLOW`). What is read is still checked by the schema and rules, masked and shown as text.
- A disk error while a send is moved in, after some of its comments are in place, can leave the planner having read a
  comment of a send that then answers 500. A decision whose name is taken is found before any comment is moved in.
