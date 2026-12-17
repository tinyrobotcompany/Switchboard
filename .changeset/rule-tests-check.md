---
"switchboard": patch
---
The pre-commit hook and CI now refuse a commit while a rule in `docs/rules/` has no test that names it. Each change writes its rules there first, then the tests, then reviews the rules and tests before any code (`docs/rules/README.md`).
