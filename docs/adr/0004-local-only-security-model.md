# 0004. Local-only security model

## Status

Accepted (on merge of the pull request that adds this record). Amended 2026-12-02 with Simon's decisions on
the port, the start command and the browser session (see "Decisions of 2026-12-02").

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
   written to Switchboard's own logs.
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
  browser for the prototype.
- **Transcript content:** shown as the terminal shows it, never logged or sent anywhere (interim rule of
  issue #22, kept for the prototype; masking is still an open decision).

## Decision of 2026-12-06 (Simon)

- **Inline styles:** `style-src 'self' 'unsafe-inline'`. The browser terminal (xterm.js 6, issue #44)
  adds its own `<style>` elements and style attributes as it draws, which `default-src 'self'` blocks.
  Scripts stay locked down: `script-src` never allows `'unsafe-inline'` or `'unsafe-eval'`, and a test
  checks that only `style-src` holds an `unsafe` keyword. The remaining risk is small, because the page
  never inserts HTML from agents or logs: terminal output is drawn by xterm.js as text. Rejected: keeping
  the strict policy, which was unverified and would likely need fragile workarounds in xterm.js.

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

Any need for remote access, a second user or a new inbound endpoint.
