# Board copy contract (SWB-085)

The board copy is how Switchboard shows a plan's GitHub board without ever contacting GitHub
(ADR-0010). An agent (the `plan-board-copy` skill, or `plan-backlog` after it creates issues) reads the
board, the plan's issues and their pull requests with its own tools, and writes
`<state>/plans/<plan-id>/board.json` (0600, at most 4 MiB), atomically: a temporary file, then rename.
The schema is [`board-copy.schema.json`](board-copy.schema.json); `boardProblems` in
`.github/scripts/plan-contracts.mjs` holds the rules a schema cannot express.

| Field | Meaning |
|---|---|
| `schemaVersion` | `1`. |
| `planId` | The plan it belongs to; a copy for another plan is refused. |
| `madeAt`, `madeBy` | When it was made and by which skill. The Plan tab shows its age (PUI-11). |
| `project` | The board: `owner`, `number` and `url`. |
| `repository` | `owner/name` of the plan's repository. |
| `gates[]` | The plan's gates: `id` (`PL2`), its `label` (`phase:pl2`) and `name`. |
| `issues[]` | Every epic and issue of the plan, at most 1,000: `number`, `backlogId` (`SWB-090`, or `null`), `title`, `url`, `state` (`open`, `closed`), `epic`, `parent` (the epic's number), the board's `status` and `priority` fields, `gate`, `labels`, `blockedBy` (issue numbers, from the brief's Dependencies section), `pullRequests` (`number`, `url`, `state`: `open`, `merged`, `closed`, and `branch`) and `body`, the brief as Markdown (at most 64 KiB). |

A copy for another plan or another `repository` than the plan's is refused. Every number in
`blockedBy` and `parent` must be an issue in the copy, a `parent` must be an epic, no issue is blocked
by itself, gate ids appear once, and every `gate` is one of its `gates`. URLs must be `https://github.com/…` issue, pull request and project addresses; anything else
is refused.

**Worked out by Switchboard, not stored:** an issue is **ready** when every issue it is blocked by is
closed (PUI-06); where that disagrees with the board's `status`, both are shown. A session works on an
issue when its branch name contains the issue's `backlogId`, ignoring letter case, or when Switchboard
started it on that issue (DSP-03).

**Shown as text, never run:** titles, labels and bodies come from GitHub and are untrusted. They are
masked for secrets and shown through the safe Markdown view (raw HTML as text, unsafe links inert),
like session text (PSEC-04, PSEC-05).
