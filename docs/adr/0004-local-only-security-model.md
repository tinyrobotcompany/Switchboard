# 0004. Local-only security model

## Status

Accepted (on merge of the pull request that adds this record). Amended 2026-12-02 with Simon's decisions on
the port, the start command and the browser session (see "Decisions of 2026-12-02"). Rule 8 amended on
2026-12-22 by ADR-0016 (reading GitHub).

## Context

Switchboard can type into terminals running agents with access to Simon's repositories and
credentials. A local web server is reachable by any web page Simon opens: through cross-site requests,
DNS rebinding and malicious WebSocket connections. Transcripts can contain secrets and customer data.
A compromise would effectively mean remote code execution on Simon's Mac.

## Decision

1. **Bind to `127.0.0.1` only.** Never `0.0.0.0`, never IPv6 wildcard. The port is configurable, with
   a fixed default: **4820** (Simon, 2026-12-02).
2. **Secret token per start:** 256 bits from a cryptographic random generator (.NET
   `RandomNumberGenerator`, ADR-0006). It is written to
   `~/.switchboard/token` (directory `0700`, file `0600`) for the hook command, and never logged.
3. **Browser session:**
   - `switchboard` opens `http://127.0.0.1:<port>/#token=…`. The page exchanges the token once (POST)
     for an `HttpOnly`, `Secure`, `SameSite=Strict`, path-scoped cookie, then removes it from the URL.
   - Every request for data (API, SSE stream, WebSocket upgrade) requires that cookie, or, for hooks,
     the token header. The static UI files (HTML, JavaScript, CSS) load without it, because the page must
     load before it can exchange the token; they contain no session data, and the Host check and the CSP
     still apply to them.
   - The cookie holds a separate 256-bit random session secret, made new at each start, not the token.
     A leaked cookie does not expose the hook token, and the other way round.
4. **Host and Origin checks:** every request needs `Host` set to `127.0.0.1:<port>` or
   `localhost:<port>`. Every state-changing request and every WebSocket upgrade also needs a matching
   `Origin`. Anything else gets 403. This blocks DNS rebinding and cross-site WebSockets.
5. **No CORS.** No `Access-Control-Allow-*` headers.
6. **Content Security Policy:** `default-src 'self'; connect-src 'self'; script-src 'self';
   style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'`. All assets are served
   locally (ADR-0001). Inline styles are allowed since 2026-12-06 (below); scripts never run inline
   unless listed by hash (ADR-0006).
7. **Input is only for owned sessions.** The WebSocket accepts keystrokes only for sessions on the
   `switchboard` tmux socket. Session ids are checked against the live list, never interpolated.
8. **No exfiltration.** No outbound network calls, no telemetry, and transcript content is never
   written to Switchboard's own logs. Recorded exceptions: the once-a-day update check (decision of 2026-12-09) and the read-only `gh`
   commands of ADR-0016 (decision of 2026-12-22).
9. **Hook endpoint** accepts only JSON up to 1 MB, with the token header, from `127.0.0.1`.

## Decisions of 2026-12-02 (Simon)

- **Port:** 4820 by default on `127.0.0.1`, changeable by configuration (issue #23).
- **Start:** manual only, with `scripts/switchboard.sh`, which builds the UI if needed, starts
  `Switchboard.Api` and opens the start-up link. No login item or LaunchAgent is installed (issue #23).
- **Page files:** the static UI files load without the cookie; every data request needs it (above).
  This resolves a conflict in the original text, which required the cookie for every request although
  the page has to load before it can exchange the token.
- **Cookie:** a separate per-start session secret, not the token (above). It is marked `Secure` although
  the server is plain HTTP: Chrome treats `http://127.0.0.1` as a trustworthy origin and keeps it
  (checked with Chrome 158), and CodeQL blocks a session cookie without the flag. Chrome is the supported
  browser for the prototype. Safari drops the cookie (Simon's Homebrew test of 2026-12-09), so both start commands
  open Chrome when it's installed. After the exchange, the page asks `GET /api/session`, which answers 204 only
  with a valid cookie, and reports "Sign-in blocked" when the browser kept no cookie.
- **Transcript content:** shown as the terminal shows it, never logged or sent anywhere (interim rule of
  issue #22, kept for the prototype; masking is still an open decision).

## Decision of 2026-12-06 (Simon)

- **Inline styles:** `style-src 'self' 'unsafe-inline'`. The browser terminal (xterm.js 6, issue #44)
  adds its own `<style>` elements and style attributes as it draws, which `default-src 'self'` blocks.
  Scripts stay locked down: `script-src` never allows `'unsafe-inline'` or `'unsafe-eval'`, and a test
  checks that only `style-src` holds an `unsafe` keyword. The remaining risk is small, because the page
  never inserts HTML from agents or logs: terminal output is drawn by xterm.js as text. Rejected: keeping
  the strict policy, which was unverified and would likely need fragile workarounds in xterm.js.

## Decision of 2026-12-09 (Simon): one outbound call, the update check

Rule 8 gains one recorded exception, so users installed with Homebrew learn of new releases (Homebrew itself says
nothing until they run it):

- **What:** `GET https://api.github.com/repos/tinyrobotcompany/Switchboard/releases/latest`, Switchboard's own public
  releases API. The request carries only `User-Agent: Switchboard/<version>` (GitHub requires one) and an `Accept`
  header: no token, no cookie, no body, no session or transcript content. GitHub sees the user's IP address.
- **When:** each time Switchboard starts, then at most once a day while it runs, counting failed attempts (amended by
  Simon on 2026-12-09: a once-a-day limit across restarts hid releases published after the morning's check). The time
  and the answer are kept in `<state directory>/update-check.json` (owner-only, like the token), so a start while
  offline still knows the last release seen. A newer release is written as one line to the terminal that ran
  `switchboard`. The page asks only the local server (`GET /api/update`, session cookie required) and never contacts
  GitHub itself.
- **Who:** only an installed Switchboard, whose start command passes the packaged version. Run from source, it never
  asks. `Switchboard__UpdateCheck=false` turns it off.
- **Safety:** a 10-second timeout and a 1 MB answer limit. Only a full release tag (`v1.2.3`) is read. The page links
  only to `https://github.com/tinyrobotcompany/Switchboard/releases/tag/v<version>`. Offline or refused never shows an
  error: the notice keeps the last release already read, if one is newer than the installed version, and otherwise
  shows nothing. A failed attempt still counts as the day's check for that run.
- **Rejected:** no check (users never hear of fixes); checking from the page (needs a `connect-src` exception in the CSP,
  and one call per page load).
- **Automatic installation at start (amended by Simon on 2026-12-09):** running `switchboard` must be all a user does.
  The start command (`packaging/switchboard`), before the server starts, makes the same single request. Only when a
  newer release exists does it run Homebrew itself (`brew update`, then `brew upgrade switchboard`) and start the new
  release. Because the server isn't running yet, nothing is replaced under it; agents live in Switchboard's tmux server
  and keep running. Offline, an unreadable answer or a failed upgrade starts the installed release. An outdated tmux no
  longer blocks the upgrade (amended by Simon, 2026-12-09, after it held back 0.27.1): Homebrew upgrades it too, and the
  agents' tmux server keeps running. tmux's client/server protocol (`PROTOCOL_VERSION` 8) is unchanged from 3.3a to
  3.8a, so the new client still reaches that server; if a future one cannot, the start says so and how to recover. Only a Homebrew install updates itself; `SWITCHBOARD_NO_AUTO_UPDATE=1` turns it off. Updating the running
  server in place stays rejected: it would replace the server under the page and its terminals.

PRD SEC-04 still holds: no session content leaves the machine, and nothing is sent that counts as telemetry.

## Decision of 2026-12-11 (Simon): images dropped on an agent

Simon drags images (from Photos or Finder) onto an agent's terminal, as he does in a native terminal. A native
terminal types the dropped file's path; a web page is only given the file's contents, never where it lives (a browser
rule that keeps a page from learning the disk's layout). So Switchboard gets one new inbound endpoint that writes files:

- **What:** `POST /api/drops`, the image as the raw body. It answers with the path of the kept copy, which the page
  pastes into the terminal; the agent reads it from there.
- **Who:** the same checks as every state-changing request: session cookie and Switchboard's own Origin (rules 3, 4).
- **Only images:** PNG, JPEG, GIF or WebP, judged by the file's first bytes, never by its name or the type the page
  gives. At most 20 MB, read with a limit, so a larger body is never kept.
- **Where:** `<state directory>/drops`, the folder 0700 and each file 0600, under a random name: nothing of the
  original name reaches the terminal or the disk. Kept for a day, removed at the next drop.
- **Rejected:** pasting the file's own path (the browser never gives it); a native helper app (ADR-0001's costs);
  uploading into the project folder (it would mix Simon's images into his repositories).

## Decision of 2026-12-14 (Simon): any file, with its own name

Simon dropped a `.md` file on an agent and it was refused (issue #162). He decided that **any file** may be dropped and
that it **keeps its own name**. This amends the 2026-12-11 decision above:

- **Any file type.** "Only images" no longer applies: the bytes are not judged. Switchboard only keeps the file and
  pastes its path. It never opens, parses or runs it, and the file is created `0600`, never runnable. What the agent
  does with the file is up to the agent, as with a file dropped in a native terminal.
- **Its own name.** The page sends the name with the file (`POST /api/drops?name=…`), and the file is kept as
  `<state directory>/drops/<random folder>/<name>`. The random folder, made `0700`, keeps every drop apart and unguessable.
  The name is cleaned before it is used:
  - only its last part is kept, so `/` and `\` cannot leave the folder;
  - control characters and invisible formatting characters are removed, such as a right-to-left override that would
    make it read differently in the terminal;
  - leading dots and spaces are removed, so the file is never hidden and never `..`;
  - it is cut to 200 bytes, with its extension kept;
  - `dropped-file` is used when nothing is left.

  The name is never logged.
- **Unchanged:** the session cookie and Switchboard's own Origin are required (rules 3, 4); at most 20 MB, read with a
  limit; kept for a day, then removed with its folder at the next drop.
- **Rejected:** limiting drops to text and documents, which Simon would keep outgrowing; random names, which would
  leave the agent with `3f9a….md` instead of `PRD.md`.
- **Risk:** small. The endpoint already wrote files, and only Simon's signed-in page can reach it. A file's content
  can now be anything, but nothing in Switchboard reads it.

## Alternatives considered

- **No auth (localhost is trusted):** exploitable from any web page via DNS rebinding. Rejected.
- **A Unix socket with a native app:** strong, but brings back the native-app costs (ADR-0001).
  Rejected for v1.
- **HTTPS with a local CA:** adds certificate management without much gain over loopback plus token.
  Rejected.

## Consequences

- Positive: closes the known local-server attack classes. Simple for a single user.
- Negative: the token must be re-exchanged after each Switchboard restart (the page reconnects
  automatically using the start-up link).
- Risks: a bug in a check. Mitigated by tests for every rejection path (wrong Host, wrong or missing
  Origin, no token, stale token, foreign session id, oversized hook body) and a `security-review` before
  G2.

## Implementation plan

SWB-040 (server, token and checks), SWB-041 (SSE), SWB-042 (static serving and CSP), SWB-061
(WebSocket checks), SWB-070 (hook endpoint).

## Validation

- The rejection-path tests pass.
- A manual check from another origin (a test page on a different port) is refused.
- `lsof -iTCP -sTCP:LISTEN` shows `127.0.0.1` only.

## Review trigger

Any need for remote access, a second user or a new inbound endpoint (the image drop of 2026-12-11 was reviewed under
this rule).

## Decision of 2026-12-22 (Simon): reading GitHub

Rule 8 gains a second recorded exception: the backend may run the fixed, read-only `gh` commands that
[ADR-0016](0016-switchboard-uses-git-and-github.md) allows, with Simon's `gh` login, started only by a POST
that passed rules 1 to 5, so the session cookie, Host and Origin are all checked; a GET never starts `gh`. They send GitHub only the command's checked arguments.
