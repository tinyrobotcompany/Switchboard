---
"switchboard": minor
---
Switchboard now knows which session each of its terminals runs, so the overview can open an agent's terminal from its session card (the page change follows). New Claude Code agents start with a session id Switchboard chooses; a resumed session keeps its id; a new Codex agent is matched to the first Codex session that appears in its folder after it starts. `GET /api/terminals` gains `sessionId`.
