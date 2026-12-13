---
"switchboard": minor
---
Switchboard now recognises the return-format reports agents end their work with (`AGENT:`, `Baseline SHA / worktree:`, … `Questions for AiC:`) in what Claude Code and Codex agents and their sub-agents write, and keeps each one field by field, word for word, with the agent that wrote it. A report missing some fields is marked partial rather than filled in, and the same report quoted again counts once. The reports are in the session data now; report cards in the page follow in #40.
