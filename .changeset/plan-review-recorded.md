---
"switchboard": minor
---
The plan history now records each output the planner records, with the sha256 of its file. After Simon asks for changes to an approval, the plan rules refuse a plan that waits for that approval again until every output it is for has been recorded anew with different content, so the Plan tab never asks him to approve again what he asked to change. A plan in which Simon has not asked for changes reads as before.
