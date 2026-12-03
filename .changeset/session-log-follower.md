---
"switchboard": minor
---
The backend now finds Claude Code and Codex session logs on its own and follows them as they are written: new lines reach the session catalog within a second, and only sessions changed in the last 24 hours are read at start-up. A log file that is replaced or truncated is read again from the start, an overlong line (over 64 MB) is kept as "line too long" without its content, and a file that fails unexpectedly stops only itself. It is not yet connected to the web server (issue #35), so nothing changes for users until then.
