# Switchboard

[![CI](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/ci.yaml/badge.svg?branch=main&event=push)](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/ci.yaml?query=branch%3Amain)
[![Security Audit](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/security-audit.yaml/badge.svg?branch=main&event=push)](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/security-audit.yaml?query=branch%3Amain)
[![Codex Review](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/codex-pr-review.yaml/badge.svg)](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/codex-pr-review.yaml)
[![Release](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/release.yml/badge.svg)](https://github.com/tinyrobotcompany/Switchboard/actions/workflows/release.yml)
[![Latest release](https://img.shields.io/github/v/release/tinyrobotcompany/Switchboard?sort=semver)](https://github.com/tinyrobotcompany/Switchboard/releases)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](docs/adr/0006-dotnet-backend-and-nextjs-ui.md)
[![Next.js](https://img.shields.io/badge/Next.js-16-000000?logo=nextdotjs&logoColor=white)](frontend/package.json)
[![TypeScript](https://img.shields.io/badge/TypeScript-5-3178C6?logo=typescript&logoColor=white)](frontend/tsconfig.json)
[![Node.js](https://img.shields.io/badge/node-%3E%3D26-339933?logo=nodedotjs&logoColor=white)](package.json)
[![Platform](https://img.shields.io/badge/platform-macOS-lightgrey?logo=apple)](#one-time-setup-per-clone)
[![Coverage gate](https://img.shields.io/badge/unit%20coverage%20gate-80%25-informational)](scripts/test.sh)
[![Conventional Commits](https://img.shields.io/badge/Conventional%20Commits-1.0.0-fe5196?logo=conventionalcommits&logoColor=white)](https://www.conventionalcommits.org)
[![Dependabot](https://img.shields.io/badge/Dependabot-enabled-025e8c?logo=dependabot)](.github/dependabot.yml)
[![Licence](https://img.shields.io/github/license/tinyrobotcompany/Switchboard)](LICENSE)

A local web dashboard for following and driving several coding agents at once: your Claude Code and
Codex sessions, and the points where they wait for you. It runs on your own Mac and listens on
`127.0.0.1` only.

## What it does

- **Every session on one screen:** Claude Code and Codex sessions from the last 24 hours, grouped by the Git
  repository of their latest command (worktrees under their main repository), with those that need you first.
  Working sessions move; sessions that wait for you pulse.
- **Agents in the browser:** "New agent" starts Claude Code or Codex in its own terminal, which you use live in the
  page. Switching away keeps it running; "End agent" ends it.
- **Continue any session here:** a session running elsewhere shows its details (formatted), and "Continue in
  terminal" resumes it in a terminal of Switchboard's own.
- **Follow a plan** from its starting timer through questions and technology review. Active plans appear newest
  first. “Your turn” marks a question or decision. After sending, check the card or the decision receipt.
  Approving A1 lets the planner draft your product requirements document. Update the planning skills
  to include `plan-prd`. For a plan paused after A1, ask its planner to continue S6 with the updated
  plan skill. Choose **Review A2**, comment on the whole PRD or a requirement, and use **Request changes**
  to get another draft. **Approve A2** finishes S6. New projects keep their PRD with the plan. Existing
  repositories also have a copy at `docs/PRD.md` on a dedicated documentation branch. Deleting the plan
  permanently removes its review copies.
- **Review architecture decisions** after A2. Update the planning skills and ask the planner to
  continue S7 for an older plan. Open **Review A3** to expand decisions, comment or request changes.
  For new projects, **Approve A3** keeps the files with the plan. For an existing repository, review
  and merge the documentation PR when ready. Ask the planner to continue to verify the merge.
  Both paths stop at S7.
- **Set up a repository** after A3. Ask the updated planner to continue S8. Confirm the
  destination and private GitHub name for a new project. Only the initial template and
  engineering controls go directly to a new repository. Use **Review setup PR on GitHub**
  to inspect the approved documents and project instructions. Request revisions on GitHub.
  After merging, ask the planner to verify the merge. A4 completes S8 and stops before S9.
- **Review a backlog** after verified setup. Update the skills to include `plan-backlog` and ask
  the planner to continue S9. Open **Review A5**. Select a single issue to approve it as
  feedback, remove it or send it back. Check the change request and send it for a fresh draft.
  Only **Approve A5** approves the whole backlog. S9 stops before publishing issues.
- **Connect a plan to its planner:** on the Plan tab, choose "Connect its planner", select the running Claude Code
  or Codex terminal, then confirm. Saved answers are announced to that terminal; Archive and Delete use the same
  selection. Plans created before private planner records were introduced need connecting once. When no planner is
  known, the confirmation tells you to end it yourself in Sessions.
- **Secrets stay hidden:** API keys (OpenAI, Anthropic, GitHub, AWS, Azure), tokens, private keys and
  `password=` / `secret:` values in what agents wrote show as `[hidden]` in every card, line and detail. The server
  hides them before the text reaches the browser; the logs are never changed, and the live terminal shows the
  agent's own screen as it is.

> **Status:** watch and control slices built; Simon's acceptance runs are under way. Next: older sessions on
> demand ([#72](https://github.com/tinyrobotcompany/Switchboard/issues/72)), session detail with the recent
> conversation ([#39](https://github.com/tinyrobotcompany/Switchboard/issues/39)), then alerts when an agent needs
> you ([#14](https://github.com/tinyrobotcompany/Switchboard/issues/14)). macOS only for now
> ([#102](https://github.com/tinyrobotcompany/Switchboard/issues/102)). What Switchboard must do is in
> [`docs/PRD.md`](docs/PRD.md), how it is built in [`docs/adr/`](docs/adr/), and the work in the
> [Switchboard project](https://github.com/orgs/tinyrobotcompany/projects/2).

## Install (macOS)

```sh
brew install tinyrobotcompany/tap/switchboard   # once; Homebrew installs tmux too
switchboard                                      # installs any new release, starts it and opens it in Chrome
```

**Google Chrome is required.** `switchboard` opens Switchboard in Chrome. Other browsers, Safari included, block its
sign-in cookie on `http://127.0.0.1` (ADR-0004), and the page then says "Sign-in blocked". If that happens, install
Chrome, stop Switchboard with Ctrl+C and run `switchboard` again: it opens in Chrome. Agents keep running meanwhile.

Nothing else is needed: the package carries its own .NET and its web page. `switchboard --version` shows the installed
version; Ctrl+C stops it. Each [release](https://github.com/tinyrobotcompany/Switchboard/releases) also attaches the
packages (`switchboard-<version>-macos-arm64.tar.gz` for Apple silicon, `-macos-x64` for Intel), which unpack into
`bin/`, `libexec/` and `share/`: `mkdir switchboard && tar -xzf switchboard-<version>-macos-arm64.tar.gz -C switchboard`,
then run `switchboard/bin/switchboard`, with tmux installed. The sections below are for working on Switchboard itself.

## Install (Linux)

With [Homebrew on Linux](https://docs.brew.sh/Homebrew-on-Linux), exactly as on the Mac: it installs tmux too, and
`switchboard` installs each new release when it starts.

```sh
brew install tinyrobotcompany/tap/switchboard
switchboard
```

Homebrew supports x64 Linux fully. arm64 Linux is a Tier 2 platform for Homebrew: the recipe has an arm64 package, but
Homebrew itself may fail to install tmux there.

On Ubuntu 24.04+ and Debian 13+ (amd64 and arm64), install from Switchboard's signed apt repository. Its key is
trusted for this repository only (`signed-by`), never system-wide:

```sh
sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL https://tinyrobotcompany.github.io/apt/switchboard-archive-keyring.gpg | sudo tee /etc/apt/keyrings/switchboard.gpg > /dev/null
echo "deb [signed-by=/etc/apt/keyrings/switchboard.gpg] https://tinyrobotcompany.github.io/apt stable main" | sudo tee /etc/apt/sources.list.d/switchboard.list
sudo apt update && sudo apt install switchboard
switchboard
```

apt installs tmux 3.4+ with it, under `/usr/lib/switchboard`, with the `switchboard` command in `/usr/bin`. New releases
come with `sudo apt update && sudo apt upgrade`: Switchboard never runs sudo itself, but when a newer release is out,
the page and the terminal say "Switchboard 0.26.0 is available: install it with `sudo apt update && sudo apt upgrade
switchboard`, then stop Switchboard with Ctrl+C and run `switchboard` again". The repository keeps the 3 newest versions. Each release also attaches
its `.deb` files (`switchboard_<version>_amd64.deb`, `_arm64.deb`): `sudo apt install ./switchboard_<version>_amd64.deb`.
Debian 12 is refused: its tmux (3.3a) is older than the 3.4 the tests run against
([ADR-0009](docs/adr/0009-linux-through-homebrew-and-an-apt-repository.md)). Without Homebrew or apt, each release attaches a package per architecture (`switchboard-<version>-linux-x64.tar.gz`, `-linux-arm64`), with its own .NET and web page:

```sh
sudo apt install tmux                       # tmux 3.4 or later
mkdir switchboard && tar -xzf switchboard-<version>-linux-x64.tar.gz -C switchboard
switchboard/bin/switchboard                 # starts it and opens it in Chrome
```

It opens `google-chrome-stable` (or `google-chrome`). Without Chrome it opens the default browser with `xdg-open` and
says Chrome is needed, as on the Mac. An unpacked package is never updated automatically: the page says when a newer
release is out.

### Updates

With Homebrew (macOS or Linux), running `switchboard` is all you do: there is no upgrade command to type. Installed with
apt, you run the apt command the notice gives (above). Each time you run it, it asks GitHub for the
latest release. When a newer one exists, it prints "Updating Switchboard 0.25.2 to 0.26.0...", installs it with
Homebrew (`brew update`, then `brew upgrade switchboard`, which it runs itself), and starts the new release. When
nothing is newer, Homebrew isn't run at all, so starting stays quick. Agents keep running throughout: they live in
Switchboard's tmux server, not in the dashboard.

It starts the release you have, with a one-line message, when you're offline or when the upgrade fails. An outdated
tmux is upgraded with it, even while agents run: they keep running, and the new tmux still reaches them. Should a
future tmux ever not, `switchboard` says so and how to recover. A release that comes out while Switchboard runs shows at the top of the page and in the
terminal: "Switchboard 0.26.0 is available: stop Switchboard with Ctrl+C and run `switchboard` to install it", with a
link to the release notes. The server also checks once a day while it runs.

- **What is sent:** one request to `api.github.com/repos/tinyrobotcompany/Switchboard/releases/latest`, carrying the
  installed version as `User-Agent` and nothing else: no sessions, no transcripts, no account. GitHub sees your IP
  address. The last check is kept in `~/.switchboard/update-check.json`, for starts without a connection. The rule is
  recorded in [ADR-0004](docs/adr/0004-local-only-security-model.md) (decision of 2026-12-09).
- **Turn it off:** `SWITCHBOARD_NO_AUTO_UPDATE=1 switchboard` starts without installing new releases;
  `Switchboard__UpdateCheck=false` also turns off the notice. Run from source (`scripts/switchboard.sh`), Switchboard
  never checks. An unpacked release archive (no Homebrew) is never updated automatically.
- **By hand:** `brew update && brew upgrade switchboard` still works, and "Watch → Custom → Releases" on the
  [GitHub repository](https://github.com/tinyrobotcompany/Switchboard) emails you about each release.

## One-time setup (per clone)

Requirements: .NET SDK 10 (backend), Node.js 26+ (UI build and repository tooling), Git, Go (only for the
local secret scanner), tmux (for the app, and for the backend tests: `brew install tmux` on macOS, `apt-get install tmux` on Ubuntu) and Google Chrome (the start command opens it). The stack is in [ADR-0006](docs/adr/0006-dotnet-backend-and-nextjs-ui.md).

```sh
sh scripts/setup-hooks.sh        # sets the repo-local core.hooksPath=.githooks; safe to repeat
git config core.hooksPath        # verify in each worktree: prints .githooks
```

Worktrees live under the ignored `.worktrees/`. Temporary files and tool caches live under the
ignored `.artifacts/`.

## Start Switchboard

```sh
sh scripts/switchboard.sh
```

It installs the UI packages and builds the static UI in `frontend/out/` when they are missing or
older than their sources, builds the server into `.artifacts/switchboard/`, and runs it in the
foreground on `http://127.0.0.1:4820`. Once the server is listening and has written this start's
token to `~/.switchboard/token`, Chrome opens the start-up link, which signs the page in. The
sidebar lists the overview, then only the agents running here (in Switchboard's own terminals), by what they
need from you, read first from what each agent's screen shows (ADR-0008): Needs you (a question or an approval), Your turn (it stopped, finished or was interrupted, and waits
for your next message; a dot marks a reply you have not opened yet), Background (its turn ended but shells still run), Working, and Idle (nothing for over ten minutes, or
never given a first message). Opening an agent marks its reply as read, in this browser only. Its Shells tab lists each background command with a Stop button and confirmation. Stopping a shell keeps its agent open. A stop requires an empty terminal prompt and no pending question or foreground work; unsupported screens show an error. The shell stays listed until Claude confirms it ended. Questions and approvals always take priority over background work (ADR-0015). Each one shows its terminal
live beside the sidebar, where you can type into it, with a Details tab, and it stays connected while you look at
another. Active Claude Code and Codex sub-agents appear in a connected graph above the terminal, with their parent as Agent in Chief. Click an agent to inspect its task, current tool, latest update, reported blocker, workflow phase, model, timing, tokens and captured reports while keeping the terminal visible. The parent agent manages the work; the graph sends no instructions. Idle and completed agents disappear, and the graph hides when none remain active. Waiting agents stay visible. The same graph is available in Details for sessions running elsewhere. Details also shows the agents' return-format reports as cards, newest first and open, older ones folded: each named after its `AGENT:`, with who wrote it, when and (for a sub-agent) its tokens, and every field word for word; a report missing fields says which. Sessions running elsewhere, and those quiet for over a day under Earlier, are on the overview: their
"Details" offer "Continue in terminal" to resume them in a terminal here. "New agent" starts Claude Code or Codex in a
folder inside your home folder and shows its terminal; Tab completes the folder as in a shell. Drag any file (an image, a `.md`, a PDF…) onto an agent's terminal to give it to the agent, as in a native terminal: Switchboard keeps a copy under its own name in `~/.switchboard/drops` for a day (owner-only, at most 20 MB) and types its path. "Appearance", in a
terminal's header, sets the theme (Midnight, Daylight, Ember or Neon), the text size, the font (JetBrains Mono, Fira Code
or IBM Plex Mono) and the cursor of that terminal alone, remembered in this browser until its agent ends; "Use for all terminals" makes its look
the default for every terminal, and "Use the default" drops its own; in the terminal, ⌘ + and ⌘ − (Ctrl on
Linux) change the text size and ⌘ 0 restores it. The surrounding interface uses the device’s system font (`system-ui`), matching the preferred mockup typography. Any colour an agent draws too faintly for the theme is lifted to 4.5:1. Each terminal's header carries its agent's colour
(warm for Claude Code, cool for Codex); an agent waiting for you says "Needs you" there and its terminal's frame pulses
(still, when the system asks to reduce motion). The tab title counts the agents waiting for you, for example
"(2) Switchboard". "Alerts", in the page header, adds a desktop notification (with the question; click it to open the
agent) and a soft chime, both off until you turn them on, and only for agents you are not looking at. In a terminal, a web address an agent prints opens in a new tab when clicked
(http and https only, never back-linked to Switchboard), and a file path (absolute, `~/`, or relative to the agent's folder, with an optional `:line` or `:line:col`) opens at that line in the editor chosen under "Open file paths in" in Appearance: VS Code, Cursor, Zed or IntelliJ IDEA, through the editor's own link, the same for every terminal and kept in this browser ("Don't open" until you choose); ⌘ F (Ctrl+Shift+F on Linux) finds text in its scrollback with
Enter and Shift+Enter for the next and previous match, and emoji take the width agents expect, so lines stay aligned. With one terminal open, the split button on another agent in the
sidebar opens it beside the first, so two agents can be watched side by side; click a pane to type in it, choose the one
beside in the sidebar to swap them, and Close split goes back to one. Leaving an agent keeps it running; "End agent", in its
terminal, ends it after you confirm. Ctrl+C in
the window running Switchboard stops the server. A second start while one is running fails because the port is taken, and opens nothing.
Optional: `Switchboard__Port` and `Switchboard__StateDirectory` change the port and the token folder.
`.github/scripts/switchboard.test.sh` proves this behaviour.

## Commands

| Command | What it does |
|---|---|
| `sh scripts/switchboard.sh` | Builds what is out of date, starts Switchboard and opens it in Chrome (see above). |
| `sh scripts/package.sh <osx-arm64\|osx-x64> <version> <out-dir>` | Builds a release package: the server self-contained (no .NET needed), the web page and the `switchboard` start command, as `switchboard-<version>-macos-<chip>.tar.gz`. Releases attach one per chip for Homebrew. |
| `sh scripts/test.sh` | The single validation entry point: repository script tests, application unit tests and the 80% line-coverage gate. The hook and CI both run it. |
| `sh scripts/test.sh --staged` | The same, against the staged snapshot (what the pre-commit hook runs). |
| `sh scripts/security.sh` | Scanner self-test, full-history and staged secret scan, action pins and permissions, dependency audit. |
| `sh scripts/security.sh secrets\|workflows\|dependencies` | One part of the security command, as the Security Scan job runs it. |

The validation fails when any test fails, when a suite or a backend test project discovers zero
tests, or when unit line coverage of a backend project (coverlet, per project) is below 80%. The
backend step restores from the NuGet lock files with `--locked-mode`. The frontend step installs with
`npm ci`, lints, builds the static export (it must write `frontend/out/index.html`) and runs Vitest
once with its 80% line threshold. Package caches live in `.artifacts/cache/`.
Repository automation under `.github/scripts/` is tested on every run but is not a coverage-gated
component.
First of all, it checks that every rule in `docs/rules/` has a test that names its ID
(`.github/scripts/check-rule-tests.mjs`); the way of working is in `docs/rules/README.md`.

## Pre-commit hook

`.githooks/pre-commit` is four lines: it runs `sh scripts/test.sh --staged`. That copies the
**staged** files into a temporary snapshot under `.artifacts/` and validates the snapshot, so an
unstaged fix cannot hide a broken staged file. It runs on every commit, including docs-only commits.
If it fails, fix the cause. Never use `--no-verify`. `.github/scripts/git-hook.test.sh` proves this
behaviour in a fixture repository and a linked worktree.

Tests that check a wall-clock limit (a start-up time, a freshness or keystroke percentile) carry
`[Trait("Category", "Performance")]`. They fail on a busy machine whatever the code does, so the hook
skips them and says so; CI (`CI=true`) runs them on every pull request. In the tests the hook runs, a wait for something that does happen allows at least 30 seconds, so a busy
machine only makes a test slower. `timing-tests.test.mjs` fails when a timing test lacks the trait or a
wait is shorter (rules TT1 to TT6, `docs/rules/TT-timing-tests.md`).

## Checks on a pull request

| Workflow | Trigger | Visible check(s) | Required |
|---|---|---|---|
| `pr-checks.yaml` | PR to `main`: opened, edited, synchronize, reopened | `Branch Name`, `PR Title (Conventional Commits)` | both |
| `ci.yaml` | PR to `main` (opened, synchronize, reopened), push to `main` | `CI Required` (changeset check + `scripts/test.sh`) | yes |
| `security-audit.yaml` | PR to `main`, push to `main`, Mondays 05:23 UTC | `Security Scan`, `CodeQL Analysis`, `Security Audit Required` (aggregate), plus GitHub's own `CodeQL` code-scanning check | aggregate only |
| `codex-pr-review.yaml` | `pull_request_target`: opened, synchronize, reopened, ready_for_review | `Codex Review` | yes |
| `ensure-codex-ruleset.yaml` | push to `main` (manual dispatch only with Simon's permission) | not on PRs | — |
| `release.yml` | `workflow_run` after `CI` succeeds on a push to `main` | not on PRs | — |

**Expected on a typical PR: 8 visible checks** (budget: 8, never more than 10), guarded by `.github/scripts/check-budget.test.mjs`. The ruleset requires
exactly five: `Branch Name`, `PR Title (Conventional Commits)`, `CI Required`,
`Security Audit Required`, `Codex Review` (`.github/required-checks.json`).

- Branch names: `^(feature|feat|fix|chore|docs|refactor|test|ci)/[a-z0-9][a-z0-9_-]*(/[a-z0-9][a-z0-9_-]*)?$` (Dependabot branches are allowed).
- PR titles: Conventional Commits, `<type>[(scope)][!]: <description>`, at most 100 characters.
- Feature-branch pushes without a PR are validated by the pre-commit hook. CI runs on the PR, so
  each check name appears once per head commit.

## Codex review

One `Codex Review` check, from `.github/workflows/codex-pr-review.yaml` with
`.github/scripts/codex-pr-review*.mjs` and the rubrics in `.github/review-rubrics/` (reused from
`tinyrobotcompany/Tempo` at `9ed2932`). It runs on `pull_request_target` with the **base** commit's
scripts and treats the PR diff as data, so PR code never runs with secrets. Critical or high findings,
a missing key, an API error, malformed output or a diff over `CODEX_REVIEW_DIFF_MAX` (120,000
characters) all fail the check.

Generated lock files (`package-lock.json`, `packages.lock.json`, `yarn.lock`, `pnpm-lock.yaml`,
`npm-shrinkwrap.json`) are not sent for review (ADR-0006). One lock file can exceed the limit on its
own. The posted review lists each skipped file with the SHA-256 of its diff, and the security audit
and Dependabot cover dependency risk. The 120,000-character limit applies to everything else. A section is skipped only when every
path it names is a lock file, so a rename to or from another file is still reviewed. More than 50
skipped lock files, or more than 5,000 characters of their paths, fails the review: split the PR. Every push triggers a paid review, so push once when the work is ready,
and never rerun it just to get another attempt.

## Security scans

| Step | Tool |
|---|---|
| Secrets (full history, plus staged locally) | gitleaks v8.24.3, built from commit `107a418…` with project-local Go caches, after a self-test that plants a fake credential generated at runtime |
| Action pins and workflow permissions | `.github/scripts/check-workflow-security.mjs`: every action pinned to a full SHA, explicit non-broad top-level `permissions:` |
| Dependencies | `npm audit --audit-level=high` for a root `package-lock.json` and for `frontend/`, and `dotnet list package --vulnerable --include-transitive` for `backend/`. An absent input is reported, not hidden |
| Static analysis | CodeQL `security-extended` for JavaScript/TypeScript, Actions and C# in one job. High-severity or error-level results block |

CodeQL results are uploaded to GitHub code scanning (the **Security** tab, free for public
repositories), including findings that block. The CodeQL job has `security-events: write`, so it runs
only pinned actions, and the high-severity gate runs in the read-only `Security Audit Required` job
(enforced by `check-workflow-security.mjs`). GitHub adds its own `CodeQL` check for uploaded
results, which is why the job is named `CodeQL Analysis`.

Every workflow step that uses an action starts with `- uses:`. The workflow check enforces this,
because the changeset exemption for Dependabot action bumps only recognises that form.

## Changesets and releases

Every PR touching a releasable path adds `.changeset/<name>.md` (format in
`.changeset/README.md`). Docs-only and action-pin-only PRs are exempt. After `CI` passes on a push to
`main`, `release.yml` runs `.github/scripts/release-plan.mjs` against **that exact commit**. It
computes the next version from the changesets added since the last reachable `v*` tag, tags the commit
`vX.Y.Z` and publishes a GitHub Release whose body is every pending note, grouped by major/minor/patch.
A retry after tagging but before publication reuses the same tag and notes. A checkout that isn't the
validated commit, or a version tag already on another commit, fails the release.

Its `Packages` job then builds both Mac packages and both Linux packages **on Linux** (`ubuntu-24.04`), with no Mac runner: the .NET SDK signs
the Apple silicon server itself. Before anything is published, `.github/scripts/check-mac-package.mjs` checks each
package: every file the Homebrew recipe installs, the version, and the Apple silicon server's signature, recomputed page
by page. Only then are the packages attached to the release and the recipe updated in `tinyrobotcompany/homebrew-tap`.
CI also builds and checks the Apple silicon package on every PR (artifact `mac-package-arm64`, kept 3 days).

`.github/scripts/check-linux-package.mjs` checks each Linux package: every file, the version and a 64-bit server for the
right architecture. The x64 server must also start in a clean container (`node:26-slim`, pinned by digest), with no ICU
or .NET, and answer `/api/health`; CI does the same on every PR. After the packages are attached, and before the tap
changes, the new recipe is installed with Homebrew on Linux (x64, `homebrew/brew` pinned by digest): `brew install`,
`brew test`, then `switchboard` must start and answer `/api/health`.

`.github/scripts/build-deb.mjs` turns each Linux package into a `.deb`. `.github/scripts/check-deb-install.sh` then runs in
clean Ubuntu 24.04 and Debian 13 containers (pinned by digest): `apt install`, `dpkg --verify`, the version, a start
that answers `/api/health`, and a removal that leaves nothing behind. The amd64 package is checked in the `Packages` job,
the arm64 one on GitHub's arm64 runner (job `Debian package (arm64)`), and only then are both attached to the release.
CI builds and installs the amd64 `.deb` on Ubuntu on every PR.

The `apt repository` job then publishes them to `tinyrobotcompany/apt`, served by GitHub Pages at
`https://tinyrobotcompany.github.io/apt`:

1. `.github/scripts/apt-repository.mjs` builds the site: the `.deb` files of the 3 newest versions, a `Packages` index
   per architecture, `dists/stable/Release` and a page with the install commands.
2. `.github/scripts/sign-apt-repository.sh` signs `Release` (`InRelease`, `Release.gpg`) with `APT_SIGNING_KEY` and
   publishes the public key as `switchboard-archive-keyring.gpg`.
3. `.github/scripts/check-apt-repository.sh` runs in clean Ubuntu 24.04 and Debian 13 containers: apt must verify the
   signature through that keyring and install the new version.
4. Only then does the job replace `tinyrobotcompany/apt`'s `main` with one fresh commit (a force-push with
   `APT_REPO_TOKEN`, Simon 2026-12-11), so its history never holds every past release.

Secrets: `APT_SIGNING_KEY` (the armored Ed25519 signing key, expires 2028-12-10) and `APT_REPO_TOKEN` (contents
read/write on `tinyrobotcompany/apt` only). To replace the key, put the new one in `APT_SIGNING_KEY`: the next release
publishes its public half, and users fetch it again with the `curl` line above. The server is built with invariant globalization, so it
never needs the system's ICU (`libicu`).

## Deployment

None. Switchboard is a local tool and is not deployed anywhere. No Azure resources, no GitHub
Environments.

## Secrets and variables (names only)

| Name | Kind | Used by |
|---|---|---|
| `OPENAI_API_KEY` | Actions secret (also a Dependabot secret, so Dependabot PRs can be reviewed) | `Codex Review` provider step only |
| `REPO_ADMIN_TOKEN` | Actions secret (fine-grained, repository Administration: write) | `ensure-codex-ruleset.yaml` |
| `CODEX_REVIEW_MODEL` | Actions variable (optional, default `gpt-5.5`) | `Codex Review` |

## Control status

| Control | State |
|---|---|
| Hook and `scripts/test.sh` | Active once `setup-hooks.sh` has run. Proven by `git-hook.test.sh` |
| PR checks, CI, security audit | Active. All green on #1 (head `c16a4e5`). PR runs are cancelled when superseded; `main` runs never are |
| Codex review | Active: every push to a PR is reviewed on its head commit (live since the bootstrap PRs). Dependabot PRs also need `OPENAI_API_KEY` as a Dependabot secret |
| Ruleset on `main` | Active ("Switchboard required checks"), read back on 2026-12-08 from `GET /rules/branches/main`: the five required checks (strict), pull request with 0 approvals, no deletion, no force push, no bypass actors. This is the branch protection; classic protection rules are not used alongside it |
| Releases | Active. Each merge to `main` with changesets is tagged and released with their notes as the body; latest [v0.18.2](https://github.com/tinyrobotcompany/Switchboard/releases/latest) |

## Troubleshooting

- **Hook does nothing:** run `sh scripts/setup-hooks.sh` and check `git config core.hooksPath`.
- **"discovered zero tests":** a selected suite found no tests. Add tests, never an empty suite.
- **Coverage below 80%:** add unit tests for the uncovered lines coverlet (backend) or Vitest (frontend) lists.
  Never exclude files.
- **"The tmux server on socket 'switchboard' was not started by Switchboard":** a server started by hand holds
  the socket. Stop it with `tmux -L switchboard kill-server` (this ends its sessions), then start again.
- **Secret scan cannot build gitleaks:** install Go, then rerun. The build cache lives in `.artifacts/tools/`.
- **Codex Review red:** open that run's log and find the failing step. Fix the cause offline. Don't
  rerun the paid review to get another attempt.

## Licence

Switchboard is licensed under the [Apache License 2.0](LICENSE).
