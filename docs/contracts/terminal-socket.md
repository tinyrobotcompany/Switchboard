# Terminal socket (SWB-061, #44)

A live terminal for an agent Switchboard started (PRD CTL-02, ADR-0002), at
`ws://127.0.0.1:<port>/api/terminals/<id>/socket`. `<id>` is the terminal id from Switchboard's tmux
adapter (a UUID).

## Listing

`GET /api/terminals` (session cookie required) lists every terminal Switchboard started, as JSON:

```json
[{"id":"6f1c1b7e-…","agent":"claudeCode","projectDirectory":"/p/Voxa","startedAt":"2026-12-06T08:00:00+00:00","sessionId":"3f1f1e0f-…"}]
```

`agent` is `claudeCode` or `codex`. `sessionId` is the session the terminal runs (the id of its log), or null while
unknown: Switchboard starts Claude Code with an id it chooses (`--session-id`), a resume keeps the id it resumes,
and a new Codex terminal runs the first Codex session launched in its folder from when it started and before the
next new Codex terminal there started, less two seconds since tmux rounds starts to the second (two started
within two seconds of each other stay unknown); that match is
kept with the terminal (in tmux), so it does not change later or after a restart. A terminal closes as soon as its agent ends (ADR-0002, issue #24), so
every listed terminal has its agent running. The page lists these terminals in its sidebar, and each opens live beside it; the old `/terminal.html` page now only goes to the overview.

## Starting and stopping (SWB-062, #45)

Both need the session cookie and Switchboard's own `Origin` (ADR-0004).

- `POST /api/terminals` with `{"agent":"claudeCode"|"codex","projectDirectory":"/absolute/path"}` starts the agent
  (PRD CTL-01) and answers 201 with the terminal, as in the list. The folder must be an existing folder
  inside the home folder (or the home folder itself), after following links, so a link pointing outside it
  is refused. The agent starts in the real folder. A refused request gets 400 and a failed start gets 500,
  both with `{"error":"…"}` saying why.
- `POST /api/terminals` with `{"resume":"<session id>"}` alone continues a session the overview shows in a new
  terminal (Simon's review, point 3): `claude --resume <id>` or `codex resume <id>`, in the folder the session was
  started in, since Claude Code finds a session from there. The agent and folder come from the session as Switchboard
  read it, never from the request, and the id must be a session id (a UUID). It answers 201 with the terminal, 404
  for a session Switchboard does not show, 400 when its folder is outside the home folder, and 500 for a failed start.
- `DELETE /api/terminals/<id>` stops the agent and its terminal (PRD CTL-03): 204, or 404 for an id
  Switchboard did not start, or 500 with `{"error":"…"}`. The page asks Simon before sending it.
- `GET /api/folders?path=<typed>` (session cookie required; like every GET, no Origin needed) answers `{"folders":[…]}`: the folders that complete
  what is typed, as Tab does in a shell (Simon, 2026-12-10). They are those inside the folder typed so far whose name
  starts with the last part typed, in any letter case, at most 100, sorted; hidden ones only when the last part starts
  with a dot. Above the home folder, only the next step towards it (`/Users/simon` → `/Users/simonholmes`), never a
  folder beside it. Nothing for a path that is not absolute: an empty list.
- `POST /api/drops?name=<file name>` (session cookie and Switchboard's Origin required) with any file as the raw body
  keeps it for the agent (Simon: images on 2026-12-11, any file on 2026-12-14, issue #162; ADR-0004): 201 with
  `{"path":"…"}`, the file under its own name in a random folder of `<state>/drops` (folders 0700, file 0600, never
  runnable). The name is cleaned: only its last part, without control or formatting characters or leading dots, at
  most 200 bytes with its extension kept, and `dropped-file` when nothing is left or no name is given. 413 with
  `{"error":"…"}` over 20 MB. Drops kept for more than a day are removed, folder and file, at the next drop. The page
  pastes the path into the terminal, escaped as macOS Terminal types a dropped file, and the agent reads the file.
- Every tmux call ends after 10 seconds, so a hung tmux gives an error instead of a request that never ends.

## Opening

The upgrade passes the same checks as every request (ADR-0004): `Host` is Switchboard, `Origin` is
exactly Switchboard's own origin, and the session cookie is valid. Otherwise the upgrade gets 403 or 401.
An id Switchboard did not start gets 404, so nothing else can be typed into (ADR-0004 §7). A request
that is not a WebSocket upgrade gets 400.

## Messages

| Direction | Type | Content |
|---|---|---|
| Server → browser | binary | The first message is the current screen, drawn on a cleared terminal with the cursor in place. Every later message is terminal output, byte for byte. |
| Browser → server | binary | Keys, typed exactly as sent (hex through `send-keys -H`, so neither a shell nor tmux interprets them). |
| Browser → server | text | Only `{"type":"resize","columns":C,"rows":R}`, with `C` and `R` from 1 to 1000. |

## Closing

| Close status | When |
|---|---|
| 1000 Normal, "The terminal ended." | The agent's terminal ended: the agent exited or was stopped. The page then removes its terminal and shows the overview. |
| 1007 Invalid payload | A text message that is not a valid resize. Nothing is typed. |
| 1009 Message too big | A message over 64 KiB. Nothing is typed. |
| 1011 Internal error, "The terminal did not accept the input." | tmux refused the keys or the resize, or the terminal ended while they were sent. The browser should not keep typing into this view. |

Closing the socket closes only this view; the agent keeps running in tmux.

## Stop one background shell

`POST /api/terminals/{id}/shells/{taskId}/stop` uses the existing cookie and same-origin guards. It accepts no command
or process ID from the caller. The task must be a known shell of that Switchboard-owned Claude session. `202` means
Claude's native stop control was invoked, not that completion has been observed. The session stream removes the
shell only after its task notification. `409` with `{ error }` means the terminal/task/state cannot safely be controlled;
`503` means the terminal is unavailable. The UI shows the error and retains the shell.

Control requires an empty input prompt and no pending question or foreground work. Browser input and resizes are rejected while the short control transaction owns the terminal; the socket closes with a visible reload instruction rather than replaying input into a changed dialog. Unexpected dialogs, unknown commands and changed task frames
fail closed. Do not retry automatically: inspect the session first after an uncertain result.

The native detail screen does not expose a task ID. If multiple active shells share the same command after whitespace normalization, Stop refuses the ambiguous selection and directs the user to `/tasks`; uniqueness is checked again before the stop key. Raw commands stay inside domain/application control verification, while snapshots remain secret-masked.
