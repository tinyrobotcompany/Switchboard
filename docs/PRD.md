# Switchboard — Product Requirements

| | |
|---|---|
| Owner | Simon (product owner, sole maintainer) |
| Status | Draft for G0 approval |
| Backlog | [Switchboard project](https://github.com/orgs/tinyrobotcompany/projects/2) (IDs `SWB-NNN`) |
| Decisions | [`docs/adr/`](adr/) |
| UI mockups | [Switchboard UI mockups](https://claude.ai/artifact/5BJQYtUU7LejS23EdAHGrD) (SWB-012; private until shared, approval in SWB-020) |
| Features | [Plan](plan/PRD.md): from idea to agent-ready plan, and the agents working on it |

## 1. Problem

Simon runs several coding agents at once: Claude Code and Codex sessions across different
repositories, often with Claude workflow sub-agents underneath. Each runs in its own terminal window.
To know what is happening he has to keep switching windows and scrolling. He misses the moments that
matter most: an agent waiting on a permission prompt, a workflow launch prompt, a question to him, or
a finished report.

## 2. Users and working model

There is one user: Simon, on his own Mac. Switchboard must fit the way he already works, as defined in
`~/.codex/AGENTS.md` and `~/.claude/CLAUDE.md` (the `custom-skills` repository):

- **Simon decides.** He approves every workflow launch (in Claude Code's own launch prompt; for the coding
  factory's Agent in Chief, once in its approved plan, ADR-0017), merge,
  deployment and hardware action. For Codex multi-agent work, he approves every outgoing assignment.
- **AiC (Agent in Chief):** the main Claude Code or Codex session that plans, launches, reviews and
  reports.
- **Workflow agents / sub-agents:** each does one bounded step, often on its own branch and worktree.
  Each ends with a fixed **return-format** report (`AGENT:`, `Baseline SHA / worktree:`, `PR(s):`, …
  `Questions for AiC:`).
- **Cost awareness:** per-agent token use is tracked. "Large workflow" warnings (over 25 agents or
  1.5 million projected tokens) must be noticed.

## 3. Goals

1. See every running agent on one screen, as completely as in the terminal: status, project, branch,
   current activity, last message and token use.
2. Never miss a moment where an agent needs Simon.
3. Drive agents from the browser: start them, type into them and stop them, without bypassing any
   approval Simon gives today.
4. Treat Claude Code and Codex equally.

## 4. Non-goals

- No hosting, accounts or remote access. Switchboard is local to one Mac.
- It does not replace Claude Code's or Codex's own interfaces, and it does not automate approvals.
- No editing of code from the dashboard. (Git operations: changed on 2026-12-22, ADR-0016.)
- No support for agents other than Claude Code and Codex in v1.

## 5. Functional requirements

IDs are referenced by backlog issues and tests.

### Observe (OBS)

| ID | Requirement |
|---|---|
| OBS-01 | Discover Claude Code sessions from `~/.claude/projects/<project>/<session>.jsonl` and follow new lines as they are written. |
| OBS-02 | Discover Codex child rollouts from their explicit subagent source and parent-thread metadata, attach their task, model and activity to the parent, and track completion/resumption. Discover Claude sub-agents from `<session>/subagents/agent-*.jsonl` and their `.meta.json` (description, model, finished), and attach each to its parent session. |
| OBS-03 | Discover Codex sessions from `~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl`. |
| OBS-04 | Derive per session: agent kind, project directory, Git branch, worktree path, model, start and last-activity time, token use and current tool. |
| OBS-05 | Recognise return-format reports in agent output and extract their fields. |
| OBS-06 | Recognise attention states: permission prompt, workflow launch prompt, question to Simon, "Large workflow" warning, error, finished. |
| OBS-07 | Tolerate unknown or changed log fields. Show "unrecognised" instead of failing, and never lose the raw line. |

### Show (UI)

| ID | Requirement |
|---|---|
| UI-01 | Overview: one card per AiC session, grouped by project, with state, agent kind, branch, current activity, last message, tokens and the age of the last activity. |
| UI-02 | Sessions that need Simon are visually highlighted and sorted first. |
| UI-03 | A live graph connects the Agent in Chief to active sub-agents above the terminal and in session details. Clicking a node reveals its task, current tool, latest message, blocker, workflow phase, model, timing, tokens and captured reports without sending input. Idle/completed nodes disappear; waiting nodes remain; an empty graph is hidden. Completed reports remain in Details. A readable live transcript shows messages, tool calls and results. |
| UI-04 | Return-format reports are shown as structured report cards, word for word. |
| UI-05 | Light and dark mode, keyboard navigation, and readable at laptop and large-monitor sizes. |

### Control (CTL)

| ID | Requirement |
|---|---|
| CTL-01 | Start a new Claude Code or Codex agent in a chosen project folder from the dashboard. It runs in a Switchboard-owned tmux session. |
| CTL-02 | Show any Switchboard-owned session as a full live terminal (colours, cursor, resizing) and send keystrokes to it. |
| CTL-03 | Stop a Switchboard-owned session, after confirmation. |
| CTL-04 | Simon can attach to the same session from a normal terminal (`tmux -L switchboard attach`). |
| CTL-05 | Sessions started outside Switchboard are shown read-only and clearly marked. |

### Attention (ATT)

| ID | Requirement |
|---|---|
| ATT-01 | Receive Claude Code hook events (for example `Notification`, `Stop`) so "waiting for you" is shown within seconds. |
| ATT-02 | Notify on attention states: highlight, optional sound and a macOS notification. Each can be turned on or off. |
| ATT-03 | Workflow launch prompts and "don't ask again" choices are **only** answered in the real terminal. The dashboard offers no shortcut for them (ADR-0005). Exception (ADR-0017): the coding factory's Agent in Chief, after Simon approves its plan in Switchboard, launches its approved workflows without a launch prompt. |
| ATT-04 | Quick-reply buttons are allowed only for ordinary tool-permission prompts. They show the full prompt text and send exactly the keystroke the terminal expects. |

### Security (SEC)

| ID | Requirement |
|---|---|
| SEC-01 | Listen on `127.0.0.1` only. |
| SEC-02 | Every data request and terminal connection needs a secret created at start-up (ADR-0004). The static UI files load without it and carry no session data. |
| SEC-03 | Reject requests whose `Host` or `Origin` is not Switchboard itself (protects against DNS rebinding and cross-site requests). |
| SEC-04 | Never send session content off the machine. No telemetry. No third-party scripts or CDNs at runtime. |
| SEC-05 | Never write transcript content to Switchboard's own logs. |

## 6. Non-functional requirements

| Area | Target |
|---|---|
| Freshness | A new log line or hook event appears in the browser within 1 second (p95) on Simon's Mac. |
| Terminal latency | A keystroke round trip through the browser terminal takes under 100 ms (p95) locally. |
| Scale | 20 concurrent sessions and 50 sub-agents without visible lag. Switchboard's own CPU use stays below 5% when idle. |
| Start-up | Ready in under 3 seconds with a year of session history on disk. Only recent sessions (log file changed in the last 24 hours, Simon 2026-12-02) are loaded at first, and older ones on demand (#72). |
| Resilience | Restarting Switchboard never stops agents: tmux sessions keep running and are re-adopted. A malformed log line affects only that line. |
| Platform | macOS (Apple Silicon and Intel), Ubuntu 24.04+ and Debian 13+ (x64 and arm64, ADR-0009). .NET 10 runtime carried by the package, tmux 3.4+, current Chrome. Node.js 26+ only to build the UI and run repository tooling (ADR-0006). |
| Quality | Unit line coverage ≥ 80% (enforced by `scripts/test.sh`). Tests use sanitised fixtures captured from real sessions, never live agents. |
| Privacy | Fixtures in the repository contain no secrets, personal data or customer content. |

## 7. Gates

Gates are milestones, not dates.

| Gate | Exit criteria |
|---|---|
| G0 — Product and architecture baseline | This PRD, ADR-0002 to ADR-0006, the UI mockups and blocking decisions approved |
| G1 — Foundations | Real samples captured and sanitised. Session model contract agreed. Readers proven on fixtures |
| G2 — Watch slice | Read-only dashboard shows live Claude and Codex sessions, sub-agents, reports and tokens on `127.0.0.1` |
| G3 — Control slice | Start, view, type into and stop agents in Switchboard-owned tmux sessions from the browser |
| G4 — Attention and approvals | Hook events, attention detection and notifications work. ATT-03 verified |
| G5 — Daily-use release | Simon uses Switchboard for a full working week. Start-up, docs and v1.0.0 done |

## 8. Open decisions

Tracked as `type:decision` issues under the "Agree product scope and architecture" epic. Open
decisions are not approved defaults.

## 9. Verified facts this PRD relies on

Inspected on Simon's Mac on 2026-12-01:

- Claude Code transcripts in `~/.claude/projects/<slug>/<session>.jsonl` with `cwd`, `gitBranch`,
  `isSidechain`, `agentId` and `message` fields. Sub-agents in `<session>/subagents/agent-*.jsonl` with
  `.meta.json` (`agentType`, `description`, `model`, `finished`).
- Codex rollouts in `~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl`.
- tmux 3.8, .NET SDK 10.0.400 and Node v26.13.1 installed.

**Not yet verified:**
- Whether sub-agents from a *workflow run* (as opposed to a direct agent call) are stored the same way.
- The Codex rollout schema.
- The exact hook event payloads.
- The attention signals in each log.

The G1 spike (SWB-030) settles these with real samples.
