---
"switchboard": patch
---
CodeQL findings now appear in the repository's Security tab (code scanning), including findings that block a pull request. The CodeQL job runs only pinned actions, and the high-severity gate runs in the read-only `Security Audit Required` job, so pull-request code never runs with permission to write code-scanning results. The job is renamed `CodeQL Analysis` because GitHub adds its own `CodeQL` check for uploaded results. A pull request now shows 8 checks, the budget, and a new test keeps check names unique and within that budget.
