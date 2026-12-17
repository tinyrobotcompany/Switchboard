# Stack review file

The stack review is what the planner produces in S5 for approval A1 (Plan PRD TCH-01 to TCH-07). It is
one file in the plan folder, `stack-review.json` (0600, at most 1 MiB), recorded in `plan.json` as an
output of kind `stackReview` for step S5. It is checked by
[`stack-review.schema.json`](stack-review.schema.json), then by `stackReviewProblems(review, plan, output)` in
`.github/scripts/plan-contracts.mjs` for the rules a schema cannot express. Callers run the schema first and the rules
only on a file it accepted; the rules also return a problem, never an exception, for input of another shape. A file
that fails either is refused as a whole. The planner writes it only through the plan writer (`plan-state`, in `custom-skills`),
which checks it the same way before recording the output.

## Fields

| Field | Meaning |
|---|---|
| `planId` | The plan it belongs to; must be the plan's `id` |
| `standard` | Where the standard stack was read (TCH-01): `file` (by default `~/.codex/AGENTS.md`, which `~/.claude/CLAUDE.md` imports; another user may keep it elsewhere), `section`, `readAt` and the `sha256` of that section, so the review shows which version of the standard it started from |
| `layers[]` | Exactly nine, once each, in the TCH-02 order: `language-runtime`, `backend`, `frontend-mobile`, `data-storage`, `hosting-iac`, `ci-cd`, `testing`, `identity-security`, `ai-agents`. Each has its `label`, what the `standard` says, the `proposal` (`keep`, `change`, `notApplicable`), the proposed `choice`, the `reason`, the questions it is `basedOn`, its `alternatives` (`name`, `for`, `against`) and the `adr` to write in S7 |
| `facts[]` | What was checked to be current (TCH-04): the `layer`, the `fact`, its `source` (an `https` URL) and the date it was checked (`checkedAt`, `YYYY-MM-DD`) |
| `standardChanges[]` | Changes proposed to the standard itself, for every project (TCH-06): the `layer` and the `proposal` |

## Rules (`stackReviewProblems`)

- The layers are the nine above, once each, in that order, each with the label the contract gives it (`STACK_LAYERS`).
- `keep` means the standard as it stands, so a keep layer names no `choice`. Any departure, a narrower choice included
  ("Swift only" from "Swift and Next.js"), is a `change` that names its `choice`. A `notApplicable` layer has no `choice`.
- A `keep` or `change` layer has at least one alternative (TCH-03).
- A `change` names the ADR to write in S7; `keep` and `notApplicable` name none (TCH-05).
- Every `keep` or `change` layer has at least one fact checked, and no fact names a layer that is not applicable (TCH-04).
- Every question a layer is based on is in the plan and answered or not applicable.
- Every `checkedAt` is a date that exists.
- Every `source` is parsed as a URL: `https`, a host with at least one dot, no user name or password, and the host
  shown in the text is the host it opens (`https://learn.microsoft.com@evil.example/` is refused).
- `standard.file` and every `source` hold no control, format (bidi marks, zero-width characters, BOM), line or paragraph
  separator character (Unicode categories Cc, Cf, Zl, Zp).
- The output is the plan's S5 output of kind `stackReview` in `stack-review.json`; a missing output is a problem.
- The output's `parts` in `plan.json` are `STACK_LAYERS`, the same ids and labels in the same order, so Simon
  can comment on one row (PIX-05) and the Plan tab can show the table (TCH-07).

## Limits

Every string has a maximum length and every list a maximum number of items (`.github/scripts/stack-review-contract.test.mjs`
refuses a schema field without one): nine layers, at most 5 alternatives a layer, 20 questions a layer, 100 facts and 20
standard changes; reasons at most 4,000 characters.

## Showing it

Every string is data written by an agent from Simon's answers and web pages. Readers show every string as text,
never as HTML or Markdown. A fact's `source` is shown as text with its URL; the schema accepts only `https` URLs
in printable ASCII without spaces, quotes or angle brackets (a non-ASCII host is written in punycode), so it can never
be a `javascript:` link or hide a direction-changing character. `standard.file` may hold any letters, but no control
characters (C0, DEL, C1), line or paragraph separators, or bidi controls. Fixed values (layer ids and labels, part ids
and labels) are checked against the contract, never only against each other.
`test/fixtures/plan/stack-review/hostile.json` is valid and holds HTML, a `javascript:` link and control characters,
so every reader is tested against it.
