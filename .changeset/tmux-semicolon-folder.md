---
"switchboard": patch
---
An agent can now be started in a project folder whose name ends in ";". tmux used to read that ";" as the end of its command, so the start failed. It never ran anything else. Found by the security review of the watch slice (docs/security/2026-12-14-watch-slice-review.md), which found no High, Critical or Medium issues.
