# 0006. .NET 10 backend and a Next.js UI served as a static export

## Status

Accepted (on merge of the pull request that adds this record). Supersedes
[ADR-0001](0001-local-node-application-stack.md).

## Context

ADR-0001 chose a Node.js backend and a framework-free browser UI. That departed from Simon's standard
stack (global `AGENTS.md` §11: a .NET 10 modular monolith with `Domain`, `Application`,
`Infrastructure` and `Api` layers), and the departure was recorded instead of being put to Simon as a
decision. Simon has now decided (2026-12-01):

- The backend follows the standard: .NET 10.
- The UI is Next.js with TypeScript, set up with the official `create-next-app` procedure.
- No `src/` folder anywhere in the repository: not in the UI, not in the backend.
- It stays a browser tab, not a desktop app.
- For the open points he asked for best practice: a static export served by .NET, Vitest with
  Testing Library, and Tailwind CSS.

ADR-0002 to ADR-0005 (tmux control, observation through logs and hooks, the local-only security model,
approvals in the real terminal) are unchanged. Only how they are implemented changes.

## Decision

**Backend: `backend/`, .NET 10 (SDK pinned in `backend/global.json`). No `src/` folder (Simon's instruction): every project sits directly in `backend/`.**

| Project | Holds |
|---|---|
| `backend/Switchboard.Domain` | The session model and event contract: sessions, agents, workflow runs, attention, tokens. No I/O. |
| `backend/Switchboard.Application` | Use cases and ports: applying events, snapshots, attention classification, the log-reader and tmux ports. |
| `backend/Switchboard.Infrastructure` | Adapters: Claude Code and Codex log readers, file following, the tmux control-mode client, the hook payload parser. |
| `backend/Switchboard.Api` | ASP.NET Core composition: token and Host/Origin checks, SSE, the terminal WebSocket, the hook endpoint, and static file serving for the UI. |
| `backend/<Project>.Tests` | xUnit tests per project, next to the project they test, with coverlet line coverage of at least 80% per project. |

- The solution file is `backend/Switchboard.sln`, following the `backend/*.sln` convention in AGENTS.md. Voxa's `backend/src` and `backend/tests` folders are deliberately not copied.
- Dependencies point inwards only (`Api` → `Infrastructure` → `Application` → `Domain`).
- Package versions are central (`Directory.Packages.props`) and locked (`packages.lock.json`).
- Nullable reference types are on, and warnings are treated as errors (`Directory.Build.props`).

**UI: `frontend/`, a Next.js app created and configured exactly as the official Next.js documentation
describes.** Nothing in its structure is invented here.

- **Create:** `npx create-next-app@latest frontend --yes`, from the
  [installation guide](https://nextjs.org/docs/app/getting-started/installation). `--yes` uses the
  recommended defaults: "TypeScript, ESLint, No React Compiler, Tailwind CSS, No src/ directory, App
  Router, Cache Components, AGENTS.md", with the `@/*` import alias and Turbopack. The folder structure
  is whatever this command generates.
- **Static export:** `output: 'export'` in the Next.js config, per the
  [static exports guide](https://nextjs.org/docs/app/guides/static-exports). `next build` writes
  `frontend/out/`, which `Switchboard.Api` serves, so there is no Next.js server at runtime. If a
  generated default (for example Cache Components) conflicts with static export, that is brought to
  Simon rather than resolved silently.
- **Tests:** Vitest with React Testing Library, per the
  [Vitest guide](https://nextjs.org/docs/app/guides/testing/vitest): its install command,
  `vitest.config.mts` and `"test": "vitest"`. The one addition is a line-coverage threshold of 80%,
  required by AGENTS.md. Scripts and CI run `vitest run` (no watch mode). Using Vitest instead of
  `node --test` is a recorded deviation from AGENTS.md, for this component only.
- **Styling:** Tailwind CSS, as generated. Colours follow the approved mockups (SWB-020).
- The terminal is xterm.js, from npm. Dependencies are locked in `frontend/package-lock.json`.

**Runtime:**
- One process (`Switchboard.Api`) on `127.0.0.1`. It serves the static UI, the API, SSE, the terminal
  WebSocket and the hook endpoint from one origin.
- Node.js is needed only to build and test the UI, and for repository tooling.

**Repository tooling stays Node** (`.github/scripts/`, `node --test`), as AGENTS.md allows.

## Alternatives considered

- **Node.js backend (ADR-0001).** One language end to end, but against the standard stack. Rejected
  by Simon.
- **Next.js server next to the .NET API.** Two processes, two origins, and cross-origin handling.
  This weakens ADR-0004's single-origin model for no runtime gain, because .NET already serves the
  API. Rejected.
- **A framework-free UI.** No build step, but the approved screens are built faster and more safely
  with React components and types. Rejected.
- **`node --test` for the UI.** Matches AGENTS.md, but React components would need hand-made DOM
  wiring. Rejected in favour of the documented Next.js setup.
- **A desktop app (Electron, Tauri, SwiftUI).** Rejected: a browser tab is enough (Simon).

**Decisions taken during scaffolding (Simon, 2026-12-01):**

- **No Cache Components.** `create-next-app --yes` (Next.js 16.4.6) generates `cacheComponents: true` and
  `partialPrefetching: true`. With `output: 'export'` the build fails ("PPR cannot be enabled in export
  mode"). Both settings are removed from the generated `next.config.ts`, and the static export stays.
  This is the only change to the generated configuration.
- **Node types match the installed Node.** The generated `"@types/node": "^20"` is replaced by `^26`,
  matching the Node.js 26 that Switchboard is built and run with. The latest Vitest, as the official
  guide installs it, then resolves.
- **Backend tests use xunit v2 on VSTest.** xunit.v3 runs on Microsoft.Testing.Platform, where the
  standard coverlet command (`dotnet test … /p:CollectCoverage=true /p:Threshold=80`) is not supported.
- **No extra folders in `backend/`.** The layer-direction test helper is kept inside each test project,
  not in a shared folder.
- **Lock files are excluded from the Codex review input.** `frontend/package-lock.json` (about 233,000
  characters) alone exceeds the 120,000-character review limit, and one file cannot be split. The
  review skips lock files and lists each skipped file with its SHA-256, so the reviewer and Simon see
  exactly what was left out. Dependency risk stays covered by `npm audit`, `dotnet list package
  --vulnerable` and Dependabot. The limit itself is unchanged.

## Consequences

- Positive:
  - Standard stack, with clean-architecture layers enforced by project references.
  - Strong typing on both sides of the event contract.
  - A single local origin for security.
- Negative:
  - Two toolchains (`dotnet`, `npm`), so `scripts/test.sh` and CI run both.
  - The hook gets slower, because it restores packages for the staged snapshot. Caches live in
    `.artifacts/`.
- **Content Security Policy:** a Next.js static export contains inline scripts. A nonce is impossible
  without a server render, so `Switchboard.Api` computes SHA-256 hashes of the exported inline scripts
  at start-up and lists them in `script-src`. It never allows `'unsafe-inline'` for scripts. Proven in SWB-042
  (#36): the export of 2026-12-04 loads in Chrome 158 with no network and no script violation. Inline
  styles are allowed since 2026-12-06 for the browser terminal (ADR-0004, decision of 2026-12-06).
- **Review size:** `frontend/package-lock.json` is large. If the scaffold PR exceeds the Codex review limit,
  the split or handling is decided with Simon before the PR is opened. The limit is never raised.
- Existing work still applies. The sanitised fixtures in `test/fixtures/` stay, and the .NET readers
  are tested against them.

## Implementation plan

1. Scaffold `backend/` (solution, four projects, four test projects, coverage gate) and `frontend/`
   (`create-next-app`, static export, Vitest, Tailwind), each with one passing smoke test.
2. Extend `scripts/test.sh`, the `CI Required` job, the security scan (`dotnet list package
   --vulnerable`, `npm audit` in `frontend/`, CodeQL C# and JavaScript/TypeScript) and the changeset paths.
   The check budget stays at 8.
3. Then SWB-031: the session model in `Switchboard.Domain`.

## Validation

This record only takes the decision. These are the acceptance criteria the scaffold pull requests
must prove; none of them is in place when this record merges.

- `scripts/test.sh` runs the backend and frontend tests with both 80% gates, through the hook and in CI.
- `dotnet build` fails on a reference that points outwards. The project graph allows only inward
  references.
- `next build` produces `frontend/out/`, and the page loads from `Switchboard.Api` with the network disabled.

## Review trigger

A need for Next.js server features at runtime, a second user, or a change to the standard stack in
`custom-skills`.
