---
"switchboard": minor
---
The backend now finds Claude Code and Codex session logs on its own and follows them as they are written: new lines reach the session catalog within a second, and only sessions changed in the last 24 hours are read at start-up. It is not yet connected to the web server (issue #35), so nothing changes for users until then.
