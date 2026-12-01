---
"switchboard": patch
---
CodeQL findings now appear in the repository's Security tab (code scanning). They are uploaded before the gate runs, so blocking findings are visible there. The job is renamed `CodeQL Analysis` because GitHub adds its own `CodeQL` check for uploaded results. A pull request now shows 8 checks, the budget, and a new test keeps check names unique and within that budget.
