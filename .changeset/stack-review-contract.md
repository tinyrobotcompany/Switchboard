---
"switchboard": minor
---
Plans have a stack review contract: the file a planner writes in step S5 for approval A1 (`stack-review.json`), with nine layers, the proposal and reason for each, alternatives, facts checked with their source and date, and the ADRs to write. It is defined in `docs/contracts/stack-review.schema.json` and `docs/contracts/stack-review.md`, and checked by `stackReviewProblems`. The `plan-stack` skill in `custom-skills` writes it. Nothing changes for users yet; the Plan tab shows the review later (TCH-07).
