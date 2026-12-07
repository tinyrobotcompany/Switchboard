---
"switchboard": minor
---
Switchboard can now continue a session it shows in one of its own terminals: `POST /api/terminals` with `{"resume":"<session id>"}` runs `claude --resume <id>` or `codex resume <id>` in the folder the session was started in. The page's "Continue in Switchboard" button follows in the next change. Sessions now also remember the folder their agent was started in.
