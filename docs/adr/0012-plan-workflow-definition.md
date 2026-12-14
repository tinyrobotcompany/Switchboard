# 0012. One workflow definition, in custom-skills, as JSON

## Status

Accepted (on merge of the pull request that adds this record). Its "How Switchboard gets it" part is superseded by ADR-0014.

## Context

Every project goes through the same planning workflow: steps S1–S12, approval points A1–A7 and the
base questions (Plan PRD §5). The planner skills and the Plan tab must never disagree about them, so
they are written once (WF-01). Simon decided on 2026-12-14 that the definition lives in the
`custom-skills` repository, beside the global instructions, since it applies to every project
(Plan PRD D-08).

## Decision

- **Where:** `custom-skills`, beside the planner skills, as `plan/workflow.json`. Changes go through a
  pull request on that repository; changing an approval point also needs an ADR there.
- **Format:** JSON with a `version` field. .NET and Node read it with no new package, and a schema
  test checks it. YAML would need a new dependency in each reader.
- **How Switchboard gets it:** it does not read `custom-skills`. At intake (S1) the planner copies the
  definition, with its version, into the plan state file (ADR-0011). Switchboard draws the steps and
  questions from that copy, so a plan keeps the workflow it started with, even after a new version.
- **Hand-written copies are not allowed:** no step or question list in skills or Switchboard code.
  Tests in both repositories check this against the definition's fixture.

## Alternatives considered

- **In Switchboard:** keeps everything in one repository, but the workflow is for all projects and is
  read by skills that live in `custom-skills`. Rejected.
- **In the `plugins` repository:** splits the planner from the other skills. Rejected.
- **Markdown with a machine-readable block:** easier to read, but two formats in one file to keep in
  step. Rejected; a README beside the JSON explains it.
- **Do nothing (steps written into each skill):** the copies would drift. Rejected.

## Consequences

- Positive: one source; every plan records the exact workflow it followed (WF-06).
- Positive: Switchboard needs no path to the skills folder.
- Negative: a fix to the workflow does not reach plans already started. That is intended.
- Risks: a skill reads one version while the plan recorded another. Mitigated by the skills always
  reading the version recorded in the plan's state file once a plan has started.

## Implementation plan

PL1: `plan/workflow.json` v1 with its schema and tests in `custom-skills`; the reader in Switchboard.

## Validation

- Schema test of the definition in `custom-skills`; a fixture copy in Switchboard's tests.
- A test that every step and question the Plan tab shows comes from the plan's recorded definition.

## Review trigger

A second kind of workflow (for example a short path, Plan PRD D-13).
