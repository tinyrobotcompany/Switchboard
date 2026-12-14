# 0014. One copy of each workflow version, beside the plans

## Status

Accepted (on merge of the pull request that adds this record). Supersedes the "How Switchboard gets
it" part of ADR-0012.

## Context

ADR-0012 has the planner copy the whole workflow definition into each plan's state file, so a plan
keeps the workflow it started with and Switchboard never reads `custom-skills`. Writing the contract
(SWB-085) showed the cost: the definition is most of every `plan.json` (about 10 KB of 20 KB), written
again on every change, and repeated in every plan and every test fixture.

## Decision

- `plan.json` records only the workflow's `name` and `version`.
- At intake the planner copies `plan/workflow.json` to `<state>/plans/_workflows/<name>-<version>.json`,
  unless that file already exists. A version's file is never changed: a changed workflow is a new
  version (ADR-0012).
- Switchboard reads the steps and questions from the file the plan names, checked against the
  workflow's schema, and still never reads `custom-skills`. The `_` prefix cannot be a plan id, so the
  folder cannot clash with a plan.

## Alternatives considered

- **Keep the full copy in every plan (ADR-0012):** simple, but large and repeated. Rejected.
- **A copy in each plan's folder, beside `plan.json`:** smaller writes, still one copy per plan.
  Rejected; versions never change, so one copy is enough.
- **Switchboard reads `custom-skills` directly:** Switchboard would need the path to the skills, and a
  plan could change workflow under its feet. Rejected (ADR-0012).

## Consequences

- Positive: `plan.json` stays small; one source per version.
- Negative: a plan whose workflow file is missing cannot be drawn. The Plan tab says so and names the
  file; the planner writes it again on its next step.
- Risks: someone edits a version's file by hand. Mitigated by the schema check, and by the planner
  comparing it with `custom-skills` when it starts a step.

## Implementation plan

SWB-085 (contract and fixtures), SWB-086 (reader), SWB-087 (planner writes the copy).

## Validation

`.github/scripts/plan-contracts.test.mjs`: a plan naming another version is refused; the fixture copy
matches `docs/plan/PRD.md`.

## Review trigger

A second workflow, or plans moved between machines.
