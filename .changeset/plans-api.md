---
"switchboard": minor
---
Switchboard now reads the plans in `~/.switchboard/plans/` and serves them at `GET /api/plans` and
`GET /api/plans/{id}`, each with the steps and approvals of the workflow version it follows. A change to a plan file
reaches the event stream (`plan` and `planRemoved` events) within a second. Plan files are treated as untrusted: only
`plans/<id>/plan.json` with a valid id is read, never through a symbolic link, and a file that is too large, not valid
JSON or refused by the plan schema or rules is not used; a plan read before keeps its last good state, marked
unreadable. Secrets in plan text are hidden. The plan endpoints need sign-in and Switchboard's Host, like the rest of the API (as on
every `GET`, Origin is not checked and no CORS headers are sent), and no plan code starts a process or opens a network connection. Nothing to do when updating.
