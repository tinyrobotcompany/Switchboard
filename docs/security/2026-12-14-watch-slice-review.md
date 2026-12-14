# Security review of the watch slice (issue #37), 2026-12-14

Reviewed against [ADR-0004](../adr/0004-local-only-security-model.md) and PRD SEC-01 to SEC-05, at `main` 15b778d.

**Result:** no High, Critical or Medium findings. There is one Low reliability finding (L-1, fixed in the same PR) and three
residual risks, all accepted by the design. A review with no findings does not prove Switchboard is secure. It shows
that the checks below were made and passed.

## Scope

- **Authorised by:** Simon, 2026-12-14 ("proceed as you proposed": #37 before his acceptance checks).
- **Target:** Switchboard built from 15b778d. It ran as a throwaway server on `127.0.0.1:4899` with its own state folder,
  home folder, empty Claude and Codex log folders, and tmux socket `switchboard-secreview`. None of Simon's logs or
  agents were read or touched.
- **Methods:** source review, `curl`/raw-socket probes, a cross-origin page in Chrome 158, the tmux integration tests,
  `npm audit --omit=dev` and `dotnet list package --vulnerable --include-transitive`.
- **Excluded:** fuzzing, Linux packages, the Homebrew/apt install path, and the hook endpoint (ADR-0004 rule 9). That
  endpoint does not exist yet, because hooks #20 and #48 are on hold.
- **Clean-up:** the server, the test page server, the tmux socket, the Chrome tab and all test files were removed. The
  start-up token of the throwaway server died with it.

## Results against ADR-0004

| Rule | Test | Expected | Result |
|---|---|---|---|
| 1. Loopback only | `lsof` listening sockets | `127.0.0.1` only | ✅ `127.0.0.1:4899` |
| 2. Token | file and folder modes; compared in constant time (source) | `0600` / `0700` | ✅ |
| 3. Session cookie | attributes; value differs from the token | HttpOnly, Secure, SameSite=Strict, Path=/api | ✅ |
| 3. Cookie required | `/api/terminals` and `/api/events` without the cookie | 401 | ✅ |
| 3. Path tricks | `/API/…`, `/api%2F…`, `//api/…`, `/api\…`, `/api/./…` without the cookie | 401 | ✅ all |
| 3. Exchange | wrong token; 5 KB body | 401 | ✅ |
| 4. Host | `evil.example`, `evil.example:4899`, `127.0.0.1:80` (DNS rebinding) | 403 | ✅ |
| 4. Host | two Host headers; no Host (raw socket) | 400 | ✅ (Kestrel) |
| 4. Origin | the exchange without Origin, with another port's Origin, or with `null` | 403 | ✅ |
| 4. Origin | starting, stopping, dropping and loading older sessions with the cookie but a wrong or missing Origin | 403 | ✅ all |
| 4. Origin | WebSocket from another port's Origin | 403 | ✅ |
| 5. No CORS | `Access-Control-*` on a foreign-Origin request and on a preflight | none | ✅ none |
| 6. CSP | CSP, `nosniff` and `no-referrer` on a refused response | present | ✅ 3 of 3 |
| 7. Owned sessions only | socket for an unknown terminal; stopping a non-UUID id | 404 | ✅ |
| 7. Start limits | `/tmp`; a link in home pointing to `/tmp`; `home/../..`; unknown agent; 17 KB body; non-UUID resume | 400 | ✅ all |
| 7. Start limits | resuming a session Switchboard does not show | 404 | ✅ |
| 7. Folder listing | `/etc/`; above home | nothing; only the step towards home | ✅ |
| 7. No shell | folder `a folder; $(touch injected) …` (existing tmux test) | nothing runs | ✅ |
| 8. No exfiltration | outbound calls (source); fonts | only the update check; fonts bundled at build | ✅ |
| 8 / SEC-05. Logs | every log call (4, source); token and cookie in the server log | no transcript text; 0 matches | ✅ |
| Drops (2026-12-11) | text file; 21 MB; PNG | 415; 413; kept `0600` under `state/drops` | ✅ |
| Static files | dot file; `../` traversal; source maps | 404 | ✅ |

**Cross-origin page in Chrome** (ADR-0004 validation), with Chrome signed in to the throwaway Switchboard and a page on
`127.0.0.1:4898`:

- Reading `/api/terminals` was blocked.
- A `no-cors` read got an opaque response the page cannot read.
- The `no-cors` POST that tried to start an agent was refused by the server (wrong Origin), and no tmux server was
  created.
- The terminal WebSocket and the event stream were refused.

The other port is *same-site*, so Chrome does send the SameSite=Strict cookie. The missing CORS headers and the Origin
check are what stop it, and both held.

**Page:**

- No raw HTML is inserted anywhere.
- Agent messages are rendered by react-markdown 10, which removes `javascript:` and other unsafe links by default; the
  CSP blocks inline script anyway.
- Terminal links open only http and https, including OSC 8 hyperlinks (`allowNonHttpProtocols: false`).
- No clipboard add-on is loaded, so an agent cannot write the clipboard with OSC 52.
- Editor links URL-encode the path, so a printed path cannot add parameters.

**Dependencies:** `npm audit --omit=dev` found 0 vulnerabilities, and no NuGet package of any project is listed as
vulnerable.

## Finding L-1 (Low, reliability): a project folder ending in ";" could not be started

- **Root cause:** tmux reads an argument that ends in `;` as the end of its command, so `-c "/…/proj;"` ended
  `new-session` early and the start failed.
- **Impact:** an agent could not be started in such a folder.
- **Not an injection:** the folder is the only text the page chooses. The text after it is Switchboard's own and is not
  a valid command, so tmux ran nothing. This was confirmed with tmux 3.8a.
- **Fix:** a final `;` is passed as `\;` (`TmuxTerminalHost.Literal`).
- **Regression test:** `A_project_folder_that_ends_in_a_semicolon_starts_there`, for `ends with;` and `ends with\;`. It
  failed before the fix, with "tmux new-session failed with exit code 1", and passes after it.

## Residual risks (accepted by the design)

1. **Any program running as Simon** can read `~/.switchboard/token` and so use Switchboard. The file is owner-only, so
   only Simon's own account can read it, and such a program could already reach his agents and credentials directly.
2. **Other local ports are the same site.** The cookie reaches Switchboard from a page on any `127.0.0.1` port.
   Writes depend on the Origin check, and reads on there being no CORS headers. Both are tested in
   `HostAndOriginCheckTests` and `ResponseAndLogHygieneTests`, and confirmed above.
3. **`style-src 'unsafe-inline'`** for xterm.js (ADR-0004, 2026-12-06). Scripts stay locked down, and no agent text
   becomes HTML.

## Not tested

- No bounded fuzzing of the WebSocket input or the log readers. The message size and type limits are covered by
  existing tests.
- The hook endpoint (rule 9) does not exist yet. Review it when #20 is taken up, as ADR-0004's review trigger requires.
