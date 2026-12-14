---
"switchboard": patch
---
Plan's board copy (`board.json`) now has a sample file and tests: a plan in Build with its board, and a refused board whose issue link is a script. The rules a schema cannot express are checked in `.github/scripts/plan-contracts.mjs`: the copy belongs to its plan and repository, every issue it refers to is in it, a parent is an epic, no issue is blocked by itself, and each gate appears once. No change in behaviour yet.
