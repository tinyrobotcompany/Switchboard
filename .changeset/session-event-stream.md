---
"switchboard": minor
---
The server now reads your Claude Code and Codex session logs while it runs and streams the sessions to the page at `GET /api/events` (server-sent events): first a snapshot of every session, then each changed session within a second. A page that reconnects gets only what changed meanwhile, or a fresh snapshot after a server restart. The log folders can be changed with `Switchboard:Logs:ClaudeProjectsRoot` and `Switchboard:Logs:CodexSessionsRoot`; a log the server has to stop reading is logged by path and error type only, never its content.
