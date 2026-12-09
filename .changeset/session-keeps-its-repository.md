---
"switchboard": patch
---
A session now keeps the name of the repository it works in. A Codex or Claude Code session that read or ran something in another repository (for example skill files) was renamed after that repository; it now stays under its own. Moving between the repository's own worktrees still updates its folder and branch, and a session started outside any repository still takes the name of the first repository it works in.
