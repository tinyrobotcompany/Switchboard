# 0001. Local Node.js 26 application with no framework, plain browser code, `ws` and xterm.js

## Status

Superseded by [ADR-0006](0006-dotnet-backend-and-nextjs-ui.md) on 2026-12-01.

## Context

Switchboard is a single-user tool that runs on Simon's Mac. It reads local files, talks to a local
tmux server and serves one browser page. Simon's standard stack (global `AGENTS.md` §11) is .NET for
backends, Node.js 22 for repository automation, and no Python. Simon approved Node.js 26 for this
repository. The tool must work offline, start fast and have very few dependencies, because it can type
into terminals and so has a large blast radius.

## Decision

- **Runtime:** Node.js ≥ 26 (`engines` in `package.json`). This is a recorded exception to the Node 22
  default in `AGENTS.md`.
- **Server:** the Node standard library (`node:http`, `node:fs`, `node:child_process`), with no web
  framework. Live updates use Server-Sent Events (SSE).
- **Terminal channel:** WebSocket through **`ws` 8.x**, which is MIT-licensed and has no dependencies.
  Node 26 has a WebSocket *client* but no server.
- **Browser:** plain ES modules, HTML and CSS, with no framework or build step. The terminal is
  **`@xterm/xterm` 6.x** with **`@xterm/addon-fit`**, both MIT-licensed with no dependencies. They are
  installed with npm, locked in `package-lock.json` and served from Switchboard itself, never from a CDN.
- **Tests:** `node --test` with the built-in coverage gate (`scripts/test.sh`, ≥ 80% of `src/`).
- **Structure:** `src/core/` holds the session model and pure parsers, with no I/O. `src/adapters/`
  holds the file watchers, tmux and hooks. `src/server/` holds HTTP, SSE and WebSocket. `public/` holds
  the browser code. Dependencies point inwards (clean architecture).

## Alternatives considered

- **.NET backend:** the standard default, but it adds a second runtime and toolchain to a
  terminal-heavy local tool, and xterm.js stays JavaScript anyway. Rejected for v1.
- **A framework (Express or Fastify, React):** faster to scaffold, but more dependencies and a build
  step. The UI is small. Rejected.
- **Writing our own WebSocket server:** possible in about 150 lines, but security-sensitive framing
  code is better taken from a proven library. Rejected in favour of `ws`.
- **Electron or another native app:** heavier, and needs signing and auto-update. A browser tab is
  enough. Rejected.
- **Do nothing (terminal splits):** works, but doesn't meet the goals in PRD §3.

## Consequences

- Positive: one language, three runtime dependencies, offline, fast start-up, easy to audit.
- Negative: no UI framework conveniences, so components are written by hand. Node 26 differs from
  the standard.
- Risks: dependency compromise. Mitigated by the lockfile, `npm audit` in Security Scan, Dependabot and
  the very small dependency count.

## Implementation plan

The package skeleton and `src/` layout arrive with the first feature PR (SWB-031).

## Validation

- `npm ls --omit=dev` lists only `ws`, `@xterm/xterm` and `@xterm/addon-fit`.
- The page loads with the network disabled.

## Review trigger

A need for a fourth runtime dependency, or Node 26 losing support.
