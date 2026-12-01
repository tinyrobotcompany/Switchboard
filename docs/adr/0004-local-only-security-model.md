# 0004. Local-only security model

## Status

Accepted (on merge of the pull request that adds this record).

## Context

Switchboard can type into terminals running agents with access to Simon's repositories and
credentials. A local web server is reachable by any web page Simon opens: through cross-site requests,
DNS rebinding and malicious WebSocket connections. Transcripts can contain secrets and customer data.
A compromise would effectively mean remote code execution on Simon's Mac.

## Decision

1. **Bind to `127.0.0.1` only.** Never `0.0.0.0`, never IPv6 wildcard. The port is configurable, with
   a fixed default.
2. **Secret token per start:** 256 bits from `crypto.randomBytes`. It is written to
   `~/.switchboard/token` (directory `0700`, file `0600`) for the hook command, and never logged.
3. **Browser session:**
   - `switchboard` opens `http://127.0.0.1:<port>/#token=…`. The page exchanges the token once (POST)
     for an `HttpOnly`, `SameSite=Strict`, path-scoped cookie, then removes it from the URL.
   - Every HTTP request, SSE stream and WebSocket upgrade requires that cookie, or, for hooks, the
     token header.
4. **Host and Origin checks:** every request needs `Host` set to `127.0.0.1:<port>` or
   `localhost:<port>`. Every state-changing request and every WebSocket upgrade also needs a matching
   `Origin`. Anything else gets 403. This blocks DNS rebinding and cross-site WebSockets.
5. **No CORS.** No `Access-Control-Allow-*` headers.
6. **Content Security Policy:** `default-src 'self'; connect-src 'self'; script-src 'self';
   object-src 'none'; frame-ancestors 'none'`. All assets are served locally (ADR-0001).
7. **Input is only for owned sessions.** The WebSocket accepts keystrokes only for sessions on the
   `switchboard` tmux socket. Session ids are checked against the live list, never interpolated.
8. **No exfiltration.** No outbound network calls, no telemetry, and transcript content is never
   written to Switchboard's own logs.
9. **Hook endpoint** accepts only JSON up to 1 MB, with the token header, from `127.0.0.1`.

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
