# Switchboard Plan — Product Requirements

| | |
|---|---|
| Owner | Simon (product owner, sole maintainer) |
| Status | Draft for PL0 approval |
| Parent | [Switchboard PRD](../PRD.md). Plan is a feature of Switchboard and inherits its working model, non-functional targets and security rules unless this document says otherwise |
| Backlog | [Switchboard project](https://github.com/orgs/tinyrobotcompany/projects/2) (IDs `SWB-NNN`, under a "Plan" epic, gates `phase:pl0`…`phase:pl5`) |
| Decisions | [`docs/adr/`](../adr/), in particular [ADR-0010](../adr/0010-plan-reaches-github-only-through-agents.md), [ADR-0011](../adr/0011-plan-state-file.md), [ADR-0012](../adr/0012-plan-workflow-definition.md), [ADR-0013](../adr/0013-plan-replies-are-separate-files.md) and [ADR-0014](../adr/0014-one-workflow-copy-per-version.md). File formats: [`docs/contracts/plan-state.md`](../contracts/plan-state.md), [`board-copy.md`](../contracts/board-copy.md) |
| UI mockups | [Switchboard Plan mockups](https://claude.ai/artifact/UN3X3BPZ5MuZWWYRoEgKRh) (five screens; private until shared). Approved by Simon on 2026-12-14 |
| Workflow | Standard workflow v1 (§5), the same for every project |
| Pilot | Switchboard itself (§8) |

## 1. Problem

Simon builds through coding agents. Getting from an idea to work the agents can do well is still done
by hand. He writes the PRD, the ADRs and the backlog issues himself, or across long chats. The result
lives partly in his head. When a brief is vague, an agent guesses: it goes off scope, skips tests or
breaks a convention (branch names, PR titles, changesets, the return-format report). Then the PR has
to be fixed or redone.

Once the work is planned, nothing links the plan to the agents doing it. Switchboard shows which
session is waiting, but not which task that session is working on, what depends on it, or whether the
plan should change because of what the agent found.

## 2. Users and working model

There is one user: Simon. Plan follows the working model in the [Switchboard PRD](../PRD.md) §2 and in
`~/.codex/AGENTS.md` and `~/.claude/CLAUDE.md` (the `custom-skills` repository):

- **Simon decides.** He approves the plan before anything is created on GitHub, every change to an
  approved plan, every agent start, and every merge.
- **Planner.** An AiC session turns Simon's idea into the plan. It asks questions, then drafts. It
  never approves its own plan.
- **Builder agents.** Claude Code or Codex sessions that Simon starts from the Plan tab, one per issue
  (DSP). Each creates its own branch and worktree, works under the project's instructions, and ends with
  the return-format report. If a builder runs a multi-agent workflow inside its issue, the global
  workflow rules apply unchanged, including Simon's approval in the launch prompt.
- **Visual and interactive.** Simon runs the workflow from the Plan tab: he sees where each plan
  stands, answers questions as cards, reads drafts rendered and approves with buttons. The planner's
  terminal stays available and always shows the same state.
- **The plan follows the conventions Simon already uses** (§10). Nothing new to learn.

## 3. Goals

1. Go from a few sentences of idea to an approved, agent-ready plan in one sitting.
2. Every issue is a brief that a coding agent can finish without asking what was meant.
3. The plan is in the places Simon already works: PRD and ADRs in the repository, tasks as issues on
   the GitHub project board.
4. See the plan and the agents working on it in one place in Switchboard.
5. What agents learn while building flows back into the plan, with Simon approving each change.
6. Treat Claude Code and Codex equally, as Switchboard does (Codex as planner from PL5, D-02).

## 4. Non-goals

- Not a general project-management tool. No Gantt charts, estimates, time tracking or team features.
- It does not replace GitHub Projects. The board stays on GitHub. Switchboard shows a copy and links to it.
- No agent starts without Simon's approval. An agent starts on a task only when Simon starts it, or when Simon
  approved that issue at A6 and Switchboard starts it in his order whenever a slot is free (DSP-04, Simon, 2026-12-25).
- No automatic approval of plans, plan changes, launches or merges (same rule as ATT-03).
- Switchboard reads GitHub only through the fixed, read-only `gh` commands ADR-0016 allows, and stores no GitHub
  token. It writes nothing to GitHub and runs no `git` command unless a later ADR allows it; agents do all writing.
- No Git operations from the dashboard (Switchboard non-goal). Agents create their own branches and
  worktrees, as they do today.
- No hosting, accounts or remote access (Switchboard non-goals apply).
- No issue trackers other than GitHub in v1.

## 5. The standard workflow

Every project goes through the same workflow, whatever its size or subject. The steps, their order,
their outputs, Simon's approval points and the base questions are fixed. Only the follow-up questions
and the content change from one project to the next. This makes plans comparable, lets agents rely on
the same structure every time, and means nothing is forgotten on a small project.

The workflow is defined once, in a versioned definition file (ADR-0012). The planner skills read it.
Each plan records the version it follows in its plan state file (ADR-0011), and a copy of each version
is kept once beside the plans (ADR-0014), which is where Switchboard reads the steps from.

### 5.1 Steps

| Step | Name | What happens | Output | Exit (who approves) |
|---|---|---|---|---|
| S1 | Intake | Simon gives the idea in a few sentences and names the target repository, new or existing | Plan record: idea, repository, workflow version | Planner confirms it understood the idea in one paragraph |
| S2 | Repository scan | The planner reads the repository (IDEA-02). For a new repository, it records "not applicable: new repository" | Scan notes: what exists, conventions found, answers to base questions the repository already gives | Automatic |
| S3 | Base questions | The planner asks every base question in §5.2, in order. Where S2 already answers one, it shows the answer and asks Simon to confirm | Dated answers to all base questions | All base questions answered or explicitly marked "not applicable" by Simon |
| S4 | Follow-up questions | The planner asks questions specific to this project, raised by the idea and the answers to S3 | Dated answers. Non-blocking questions become `type:decision` issues | Simon says the questions are done |
| S5 | Tech stack review | The planner reads the standard stack from the global `AGENTS.md` §11 and reviews it against this project's answers, layer by layer (TCH). For each layer it proposes: keep the standard, change it (with the reason), or not applicable. It also flags any part of the standard that looks out of date | Stack review: one table, one row per layer, with the proposal, the reason and the trade-offs. Each change from the standard is listed for an ADR in S7 | **A1: Simon approves the stack** |
| S6 | PRD | The planner writes `docs/PRD.md` (SPEC-01, SPEC-02, SPEC-04) | PRD on a `docs/` branch | **A2: Simon approves the PRD** |
| S7 | Decisions | The planner writes the ADRs (SPEC-03) | ADRs and index on the same branch, as one PR (SPEC-05) | **A3: Simon merges the PR** |
| S8 | Repository and agent set-up | For a new repository, the planner creates it from the standard template (AGT-04). For every repository, it writes or updates the project's agent instructions: `AGENTS.md`, `CLAUDE.md` and project skills (AGT-01 to AGT-03) | Set-up and instructions on a `chore/` branch, as one PR | **A4: Simon merges the PR** |
| S9 | Backlog draft | The planner drafts epics, issues, labels, dependencies and gate assignments (BKL, BRF) | Backlog draft shown to Simon in full | **A5: Simon approves the backlog** |
| S10 | Board | The planner creates the issues and adds them to the project board (BKL-01 to BKL-08) | Issues on GitHub, on the board | Every approved issue exists once on the board |
| S11 | Build | For each ready issue, Simon starts an agent (DSP). The agent works under the instructions from S8 | One PR per issue, ending with a return-format report | **A6: Simon starts each agent and merges each PR** |
| S12 | Feedback | Questions and plan gaps from agents' reports are shown on the plan (FBK). Lessons that apply to every future issue become proposed changes to the agent instructions | Proposed plan and instruction changes as diffs | **A7: Simon approves each change.** An approved change goes back to the earliest step it affects (S5 for the stack, S6 for the PRD, S7 for a decision, S8 for agent instructions, S9 for the backlog) |

Steps S1 to S10 run once per project, in this order, and none can be skipped. A step can be marked
"not applicable" only with a recorded reason. S11 and S12 repeat until the last gate is met.

**S6 storage clarification (Simon, 2026-12-22).** The planner keeps a private Markdown review copy.
For existing repositories it matches the PRD on a dedicated documentation branch. New projects have
no repository yet, so the review copy is the S6 deliverable and is retained for later transfer.

**S7 clarification (Simon, 2026-12-23).** After A2, review the decision index and individual ADRs in
the Plan tab. Comment or request a revision there. For new projects the private snapshot and explicit
A3 approval in the tab replace the repository and merge requirements in SPEC-03 and SPEC-05.
For existing projects the planner verifies Simon merged the reviewed documentation PR with the
approved PRD, index and decisions. Switchboard makes no GitHub calls for A3. Stop after A3.

**S8 clarification (Simon, 2026-12-24).** On continuing after A3, a brand-new empty repository
may receive one initial main commit containing only the standard template and engineering
controls. Protect main before delivering project content. Existing repositories have no such
exception. Transfer new projects’ approved PRD and ADRs with the agent instructions through
one chore/ PR. The Plan tab links to GitHub. Only Simon’s verified merge closes A4. Stop at S8.

### 5.2 Base questions

Asked in S3 for every project, in this order. The tech stack group (Q-09 to Q-12) feeds the stack
review in S5. Each offers likely answers (from S2, or Simon's usual choices) and accepts free text.

| ID | Group | Question |
|---|---|---|
| Q-01 | Product | What problem does this solve, and for whom? |
| Q-02 | Product | Who are the users: Simon only, a customer, the public? |
| Q-03 | Product | Who is the customer or owner, if not Simon? Is there a contract or quote behind it? |
| Q-04 | Product | What does "done" look like for the first version? How will Simon know it works? |
| Q-05 | Product | What is explicitly out of scope? |
| Q-06 | Product | Is there a fixed date or event it must meet? (Gates stay milestones; a date is recorded as a constraint.) |
| Q-07 | Platform | Which platforms and devices: web, iOS, Android, desktop, command line, hardware? |
| Q-08 | Platform | New repository or existing one? Under which GitHub organisation? |
| Q-09 | Tech stack | Does the standard stack in `AGENTS.md` fit this project as it is? If not, which layers don't fit, and why? |
| Q-10 | Tech stack | Does the customer or the target platform impose any technology (language, cloud, database, identity provider, app stores)? |
| Q-11 | Tech stack | Who will maintain it after delivery: Simon, the customer's team, someone else? Which technologies must they be able to work with? |
| Q-12 | Tech stack | Are there constraints on cost, performance, offline use or scale that the standard stack may not meet? |
| Q-13 | Technical | Where does it run: local only, Azure (which region, if not the default), app stores, the customer's infrastructure? |
| Q-14 | Technical | Which outside services or APIs does it depend on? |
| Q-15 | Technical | Which paid services will it use, and what may it cost to run each month? (Each new paid service needs an ADR.) |
| Q-16 | Data and security | What data does it hold: personal data, children's data, customer content, secrets? Any legal or compliance needs (for example GDPR, or the EU AI Act when it uses AI)? |
| Q-17 | Data and security | Who may see or change what? Are accounts needed? |
| Q-18 | Delivery | Which agents build it: Claude Code, Codex or both? |
| Q-19 | Delivery | The issue ID prefix (for example `SWB`) and the project board to use or create |
| Q-20 | Delivery | Licence and visibility: private, open source, which licence? |
| Q-21 | Delivery | What is the smallest first slice worth using? (It becomes the first build gate) |

Changing the base questions or the steps is a change to the workflow definition: a PR on the
definition file, a new workflow version, and an ADR if it changes an approval point.

### Workflow (WF)

| ID | Requirement |
|---|---|
| WF-01 | The steps in §5.1 and the base questions in §5.2 are defined in one versioned workflow definition file (ADR-0012). The skills read it; Switchboard reads the copy of the version each plan names (ADR-0014). Neither keeps its own hand-written list. |
| WF-02 | The planner follows the steps in order and does not start a step before the previous one's exit is met. |
| WF-03 | A step marked "not applicable" records who decided it and why. |
| WF-04 | All base questions are asked in every project. Follow-up questions are asked only after all base questions are answered. |
| WF-05 | The planner never passes an approval point (A1 to A7) without Simon's explicit approval, given only in the Plan tab (PIX-04; Simon, 2026-12-17). |
| WF-06 | Each plan's PRD header records the workflow version it followed and the date each approval was given. |
| WF-07 | The Plan tab lists active plans newest first and shows the current step. Hide future approvals during questions and follow-up confirmation. Count only outstanding actions as "needs Simon" (UI-02, PTC1–PTC10). |
| WF-08 | An approved plan or instruction change in S12 goes back through the steps from the earliest one it affects (§5.1). |

## 6. Functional requirements

IDs are referenced by backlog issues and tests. Prefixes do not overlap with the Switchboard PRD.

### Capture and clarify (IDEA)

| ID | Requirement |
|---|---|
| IDEA-01 | Simon starts a plan from a short free-text idea and a target repository (new or existing). |
| IDEA-02 | The planner reads the target repository first, if there is one: README, existing PRD, ADRs, `AGENTS.md` / `CLAUDE.md`, open issues and labels. |
| IDEA-03 | Before drafting, the planner asks the base questions (§5.2), then follow-up questions for this project (S4). Each question offers likely answers and accepts free text. |
| IDEA-04 | Answers are recorded with their date as decisions ("Simon decided on YYYY-MM-DD: …"), the way existing issues record them. |
| IDEA-05 | Questions that block are asked before drafting. Ones that don't block become `type:decision` issues. |

### Specification (SPEC)

| ID | Requirement |
|---|---|
| SPEC-01 | The planner writes `docs/PRD.md` in the Switchboard PRD format: header table (owner, status, backlog link, decisions link), Problem, Users and working model, Goals, Non-goals, Functional requirements with prefixed IDs, Non-functional requirements, Gates, Open decisions, Verified facts. |
| SPEC-02 | Gates are milestones, not dates, each with exit criteria. Gate names match the `phase:` labels used on the board. |
| SPEC-03 | The planner writes one ADR per significant decision in `docs/adr/NNNN-<slug>.md`, using the `architecture-decision-records` skill template, and updates the index table in `docs/adr/README.md`. Each ADR is accepted when Simon merges it. |
| SPEC-04 | Facts the plan relies on are listed under "Verified facts" with where and when they were checked. Assumptions are listed under "Not yet verified". Nothing unverified is stated as fact. |
| SPEC-05 | The PRD and ADRs are delivered as a pull request on a `docs/` branch with a Conventional Commits title. Nothing reaches `main` without Simon's merge. |

### Backlog on GitHub (BKL)

| ID | Requirement |
|---|---|
| BKL-01 | Once Simon approves the backlog, the planner creates it as GitHub issues in the target repository and adds them to the project's organisation project board. GitHub issues are the only source of truth for tasks (D-01). |
| BKL-02 | Each issue gets an ID in the project's prefix (`SWB-NNN` for Switchboard; one prefix per project) and a title that states the outcome in plain words. |
| BKL-03 | Issues are grouped under `epic` issues. Each child is linked to its parent as a GitHub sub-issue and carries the "Parent issue: [SWB-005 #12](…)" line. |
| BKL-04 | Labels use the existing scheme: `epic`, `P0`–`P2`, `phase:gN` per gate, `type:api`, `type:backend`, `type:web`, `type:decision`, `type:docs`, `type:infra`, `type:qa`, `type:security`, `accessibility`, plus `enhancement` / `bug` / `documentation`. Plan's own gates inside Switchboard use `phase:pl0`…`phase:pl5` (D-06). Missing labels are created with the same names in a new repository. |
| BKL-05 | Dependencies between issues are recorded in the issue's **Dependencies** section ("Blocked by SWB-031 #…") so that "ready" can be worked out. |
| BKL-06 | The planner shows the full backlog to Simon for approval before creating anything, and creates nothing he has not approved. |
| BKL-07 | Re-running the planner on an existing plan updates issues rather than duplicating them. Closed issues are never reopened or rewritten. |
| BKL-08 | New issues are added to the board with the board's **Status** (Backlog, Ready, In Progress, Done) and **Priority** (P0, P1, P2) fields set. |

### Agent-ready brief (BRF)

| ID | Requirement |
|---|---|
| BRF-01 | Every issue body uses the current template's sections, in this order: **Outcome**, **Context**, **Read first** (new), **Tasks**, **Acceptance criteria** (checkboxes), **Dependencies**, **Planning** (priority, initial status, gate), **Validation**. The "Parent issue" line comes first, as today (D-03). |
| BRF-02 | Each acceptance criterion can be checked by a test or by looking at the result. Vague criteria ("works well", "is fast") are not allowed. |
| BRF-03 | Context names the requirement IDs the issue covers (for example `OBS-03`), the ADRs it follows and Simon's dated decisions. |
| BRF-04 | **Read first** names the files, docs, instruction files and skills the agent must read before starting. Delivery rules (branch name, PR title, changeset, return-format report) are not repeated in each brief: they live in the project's `AGENTS.md` (AGT-02), which replaces today's "Shared delivery rules" section (D-03). |
| BRF-05 | One issue is one bounded step that a single agent can deliver as one PR. Larger work is split. |

### Tech stack review (TCH)

| ID | Requirement |
|---|---|
| TCH-01 | The standard stack is the one defined in the global `AGENTS.md` §11. The planner reads it there and never from its own copy, so the review always starts from the current standard. |
| TCH-02 | The review covers every layer, each as one row: language and runtime, backend, frontend or mobile, data and storage, hosting and infrastructure (IaC), CI/CD, testing, identity and security, AI and agent frameworks. Layers that don't apply are marked "not applicable". |
| TCH-03 | For each layer the planner proposes **keep**, **change** or **not applicable**, with the reason taken from the project's answers (Q-07 to Q-16) and at least one alternative with what speaks for and against it. |
| TCH-04 | The planner checks that each standard choice is still current: supported versions, end-of-support dates, licence changes. Each such fact is listed with its source and the date checked (SPEC-04). |
| TCH-05 | Each approved change from the standard becomes an ADR in S7. Keeping the standard needs no ADR. |
| TCH-06 | Where the review suggests the standard itself should change for all projects, the planner proposes it as a PR on the `custom-skills` repository, separate from this project. The project goes ahead on what Simon approved at A1. |
| TCH-07 | In the Planning view the stack review is shown as a table with one row per layer, its proposal, reason and alternatives. Simon can approve, change or comment on each row (PIX-05) before approving the whole stack (A1). |

### Agent instructions (AGT)

The planner instructs the builder agents through the files they already read, not only through the
issue text. There are three layers:

| Layer | Files | Who changes it |
|---|---|---|
| Global | `~/.codex/AGENTS.md`, `~/.claude/CLAUDE.md` and global skills (the `custom-skills` repository) | Simon only. The planner may propose a change as a PR on `custom-skills`, never edit it in place |
| Project | `AGENTS.md`, `CLAUDE.md` and project skills in the target repository | The planner, in S8 and S12, through PRs Simon merges |
| Issue | The brief (BRF) | The planner, in S9 and S12 |

Each layer adds to the one above and never contradicts it. What applies to every issue goes in the
project layer, not in each brief.

| ID | Requirement |
|---|---|
| AGT-01 | In S8 the planner writes or updates the project's `AGENTS.md`: what the project is, links to the PRD and ADRs, the repository layout, how to build and test (`scripts/test.sh`, `scripts/security.sh` or the project's own), and the conventions in AGT-02. |
| AGT-02 | The project instructions state the delivery rules every builder agent follows: branch names (`<type>/<description>`), Conventional Commits PR titles, one changeset per PR, never bypassing the pre-commit hook, tests and coverage gate, the return-format report, and what needs Simon's approval. |
| AGT-03 | `AGENTS.md` is the single source for project instructions, read by Codex. `CLAUDE.md` points Claude Code to it and adds only what is specific to Claude Code, so the two never drift apart. |
| AGT-04 | For a new repository, S8 starts from `simonholmes001/project-template` (`scripts/new-project.sh`, `apply-template.sh`) and the `repository-bootstrap` skill (D-10). |
| AGT-05 | When a kind of task will recur in a project (for example "add an API endpoint the way this repository does it"), the planner proposes a project skill for it in S8 or S12, rather than repeating the steps in every brief. Project skills go in Claude Code's project skills folder; a Codex equivalent follows with the Codex planner (D-11). |
| AGT-06 | Project instructions never repeat or override the global layer. Where a project needs a rule that conflicts with it, the planner raises it as a question to Simon. |
| AGT-07 | Each brief names the instruction files and skills the agent must read first (BRF-04). |
| AGT-08 | Project instructions contain no secrets and no customer content beyond what the PRD already holds. |

### Planner skills (SKL)

The planning steps are packaged as skills, one per step group, so each can be improved and tested on
its own. They live in the `custom-skills` repository with the workflow definition (ADR-0012) and run in
Claude Code first, Codex from PL5 (D-02).

| ID | Skill | Steps | Does |
|---|---|---|---|
| SKL-01 | `plan-intake` | S1–S4 | Intake, repository scan, base and follow-up questions, dated answers |
| SKL-02 | `plan-stack` | S5 | Reads the standard stack, reviews it layer by layer, checks it is current, and lists the ADRs to write |
| SKL-03 | `plan-prd` | S6 | Writes the PRD in the standard format |
| SKL-04 | `architecture-decision-records` (existing) | S7 | Writes ADRs and the index. Reused as it is |
| SKL-05 | `plan-repo-setup` | S8 | Creates a new repository from the standard template (AGT-04) |
| SKL-06 | `plan-agent-instructions` | S8, S12 | Writes and updates `AGENTS.md`, `CLAUDE.md` and project skills (AGT-01 to AGT-07) |
| SKL-07 | `plan-backlog` | S9–S10 | Drafts the backlog, writes the briefs, creates labels and issues and adds them to the board |
| SKL-08 | `plan-board-copy` | S10–S12 | Reads the board and the plan's issues and PRs from GitHub and writes the board copy (ADR-0010) |
| SKL-09 | `plan` | S1–S10 | Runs the whole workflow in order, calls the skills above, and stops at each approval point (WF-02, WF-05) |

| ID | Requirement |
|---|---|
| SKL-10 | Each skill reads the workflow definition for its steps and questions. None has its own copy (WF-01). |
| SKL-11 | Each skill can be run on its own (for example `plan-agent-instructions` on an existing repository), and checks that the steps before it are complete. |
| SKL-12 | Each skill has tests against sample inputs (`node --test`), and its output is checked against the formats in §6 (for example, every brief has the BRF-01 sections, and every state file it writes passes the ADR-0011 schema). |
| SKL-13 | Every skill keeps the plan state file up to date (ADR-0011) as it works, so the Plan tab and the terminal always show the same state. |

### Plan tab in Switchboard (PUI)

Screens 1, 4 and 5 of the mockups.

| ID | Requirement |
|---|---|
| PUI-01 | Plan is its own top-level tab in Switchboard, beside Sessions. It opens on a list of all plans, each showing its repository, current workflow step (WF-07), gate progress and whether it needs Simon. Selecting a plan opens it. |
| PUI-02 | The Plan tab shows how many plans need Simon, the same way sessions that need him are flagged, so a waiting approval is seen from either tab. |
| PUI-03 | Each plan has two views, **Planning** (S1–S10: questions, drafts and approvals, PIX) and **Build** (S11–S12: the board, ready issues, agent starts and feedback). A plan opens on Planning until its backlog is on the board (S10), then on Build. Simon can switch between the two at any time. The builder agents themselves, with their cards and terminals, stay in Sessions. |
| PUI-04 | The planner's own session is listed in Sessions, marked "Planner" with the plan's name. Simon answers, approves, requests changes and comments only in the Planning view (Simon, 2026-12-17). |
| PUI-05 | The Build view shows the epics and issues from the board copy (ADR-0010) with status, priority, gate and dependencies. |
| PUI-06 | Issues whose dependencies are all closed are shown as **ready**. Where this disagrees with the board's own Status field, both are shown. |
| PUI-07 | An issue that an agent session is working on shows that session's state (working, waiting for Simon, finished), using Switchboard's existing state and attention signals. A waiting session is highlighted on its issue, too. |
| PUI-08 | Sessions and Plan link both ways. A session working on an issue shows the issue ID and title on its card, which opens the issue in the Plan tab. An issue with a session opens that session in Sessions or its terminal. |
| PUI-09 | Each issue opens to its full brief, with links to the issue on GitHub and to its PR. |
| PUI-10 | The PRD's gates are shown as milestones, with how many of each gate's issues are closed. |
| PUI-11 | The Build view shows how old the board copy is, and has a **Refresh** button that asks for a new copy (D-14). |
| PUI-12 | The Plan tab uses Switchboard's current look and works with the mouse like the rest of Switchboard. Keyboard-only use and a light theme come with #41, for all of Switchboard at once. |

### Interactive planning in the browser (PIX)

Screens 2 and 3 of the mockups. Simon can run the whole workflow from the Plan tab, without switching
to the planner's terminal. He reads what the planner produced, answers its questions and approves or
sends back each step with buttons. The terminal stays available and shows the same state.

These approvals are Plan's own approval points (A1 to A7). They are not the agents' tool-permission
or workflow-launch prompts, which stay in the real terminal (ATT-03, ADR-0005). Merging a PR stays on
GitHub. The Plan tab links to the PR and shows when it is merged.

| ID | Requirement |
|---|---|
| PIX-01 | Start a plan from the Plan tab: type the idea, pick or name the repository, choose the planner agent, and click Start. This starts the `plan` skill (SKL-09) in a Switchboard-owned session (CTL-01), shown in the tab with a link to its terminal. |
| PIX-02 | The planner's questions (S3, S4) appear in the tab as cards: the question, its likely answers as buttons, and a free-text box. Simon can answer several at once, leave one for later, or mark it "not applicable" with a reason (WF-03). |
| PIX-03 | Each step's output is shown rendered and readable in the tab: the PRD and ADRs as formatted documents (with the existing safe Markdown view, PSEC-05), the agent instructions as files, the backlog draft as a list of epics and issues with their briefs, labels and dependencies. |
| PIX-04 | At each approval point the tab shows **Approve**, **Request changes** (with a comment) and, where a step has one, **Open PR on GitHub**. Request changes sends the comment to the planner, which revises and asks again. |
| PIX-05 | Simon can comment on one part of an output (a requirement, an ADR paragraph, one issue, one stack row) as well as on the whole. Comments go to the planner with the part they refer to. |
| PIX-06 | For the backlog draft (A5), Simon can approve, remove or send back single issues as well as the whole backlog. Nothing is created on GitHub until the backlog as a whole is approved (BKL-06). |
| PIX-07 | Plan changes from S12 (FBK-02) are shown as a diff with the same Approve / Request changes buttons. |
| PIX-08 | Every answer, approval and request for changes is recorded with its date in the plan's history and passed to the planner (ADR-0011). Whether given in the tab or the terminal, the planner and the tab show the same state within 1 second of the state file changing (Switchboard freshness target). |
| PIX-09 | A button acts once. Double clicks, a reloaded page or a second open tab never approve twice or approve a step the planner has already moved past (ADR-0013: one reply file per target and revision, created once). |

### Starting agents on issues (DSP)

| ID | Requirement |
|---|---|
| DSP-01 | From a ready issue, Simon starts a Claude Code agent (the Agent in Chief; Claude Code only, Simon, 2026-12-23, #227) in the issue's repository, in a Switchboard-owned tmux session (CTL-01). The agent creates its own branch and worktree as its first step, following `branch-discipline`. |
| DSP-02 | The agent starts with a fixed first instruction that names the issue and tells it to read the issue's brief and the project's `AGENTS.md`. Switchboard does not paste the brief's text. |
| DSP-03 | The session is linked to the issue, so PUI-07 can show it. A session started outside Switchboard is linked when its branch name contains the issue ID, ignoring letter case (`swb-171` matches `SWB-171`). |
| DSP-04 | An agent starts only on Simon's approval: either he starts it for one issue, or he approved that issue at A6, in the Plan tab, as part of a batch (Simon, 2026-12-25, #244). With a batch, Switchboard starts the approved issues in Simon's order, never more than 2 runs at once (ADR-0017, ADR-0018), starting each one as soon as fewer than 2 runs are going. A ready status alone never starts anything. Simon can take an issue out of the batch until it starts. No start ever bypasses any approval in the agent's own terminal (ATT-03): every Agent in Chief still asks Simon about its issue first, every workflow launch still needs his approval, and he merges every PR. |

### Feedback (FBK)

| ID | Requirement |
|---|---|
| FBK-01 | When an agent's return-format report (OBS-05) lists questions or unresolved findings, Plan shows them on the issue. |
| FBK-02 | A proposed plan change (new issue, changed acceptance criterion, new decision) is shown to Simon as a diff and is applied only after he approves it. The planner applies it on GitHub. |
| FBK-03 | Merged PRs close their issues through GitHub's normal links ("Closes #N"). Plan reads the result from the board copy and does not close issues itself. |

### Security (PSEC)

| ID | Requirement |
|---|---|
| PSEC-01 | All Switchboard security rules (SEC-01 to SEC-05, ADR-0004) apply, with ADR-0004 rule 8 as amended by ADR-0016 (fixed, read-only `gh` reads). |
| PSEC-02 | Switchboard contacts GitHub only through the fixed, read-only `gh` commands ADR-0016 allows, with Simon's `gh` login, and stores no GitHub token. All GitHub writing is done by agents, through their own tools, with Simon's approvals; any Switchboard write or `git` command needs a later ADR. (Before 2026-12-22, ADR-0010: no GitHub contact at all.) |
| PSEC-03 | Session transcript content is never written to GitHub by Switchboard. |
| PSEC-04 | Briefs never contain secrets. The secret masking used for session text is also applied to everything shown from plan files. |
| PSEC-05 | Plan files are written by agents and treated as untrusted: they are checked against their schema and size limit before use, shown through the existing safe Markdown view (raw HTML shown as text, unsafe links inert), and never run. |
| PSEC-06 | Switchboard writes only Simon's answers and approvals, only as new reply files in the plan folders under its own state folder (never `plan.json`), and only through the existing authenticated API (ADR-0004, ADR-0013). |

## 7. Non-functional requirements

Switchboard's targets (Switchboard PRD §6) apply. In addition:

| Area | Target |
|---|---|
| Plan state freshness | A change to a plan state file appears in the Plan tab within 1 second. |
| Board freshness | The board copy is refreshed by the planner at every step it completes, and on Refresh. The Plan tab always shows the copy's age. |
| Plan size | 300 issues across 20 epics show without visible lag. |
| Offline | With no network, the Plan tab shows the last board copy with its age. Watching sessions keeps working. |
| Brief quality | In the pilot, at least 8 in 10 issues are delivered by one agent without the agent asking what was meant (measured from the "Questions for AiC" field of return-format reports). |
| Quality | Unit line coverage ≥ 80% (`scripts/test.sh`). Tests use recorded fixture files, never live GitHub calls. |

## 8. Gates

Gates are milestones, not dates. The visual workflow is built step by step, so each gate ends with
something Simon uses in the Plan tab. The backlog for PL1 and PL2 is drafted by hand by the AiC, with
Simon's approval. From PL3 on, Plan's own remaining backlog is made with Plan.

| Gate | Exit criteria |
|---|---|
| PL0 — Product baseline | This PRD, ADR-0010, ADR-0011 and ADR-0012 merged. Decisions D-01 to D-12 recorded (§9) |
| PL1 — Contracts | Workflow definition v1 in `custom-skills` (ADR-0012) and the plan state file and board copy schemas (ADR-0010, ADR-0011), each with fixture files and tests, merged. Switchboard reads fixture plans |
| PL2 — Start and answer | Start a plan from the Plan tab (PIX-01) and answer the base and follow-up questions as cards (PIX-02); `plan-intake` (SKL-01) runs S1–S4. Plan list and step rail as in mockup screens 1 and 2 |
| PL3 — Draft and approve | S5–S10 with approvals A1–A5 in the tab (PIX-03 to PIX-06, TCH-07), skills SKL-02 to SKL-09. Plan's own backlog for PL4 and PL5 is made this way |
| PL4 — Build | Build view, board copy and Refresh, ready issues, starting agents and the links with Sessions (PUI-05 to PUI-11, DSP-01 to DSP-04). Mockup screens 4 and 5 |
| PL5 — Feedback and daily use | FBK-01 to FBK-03 and PIX-07. Codex as planner (D-02). Simon plans and builds one new project (not Switchboard) end to end with Plan. Brief-quality target met |

## 9. Decisions

Simon decided on 2026-12-14:

| ID | Decision | Outcome |
|---|---|---|
| D-01 | Where tasks live | GitHub issues are the only source of truth for tasks; the repository holds the PRD and ADRs |
| D-02 | Codex as planner | Claude Code first; the Codex planner comes in PL5 |
| D-03 | Brief sections | Keep the current long issue template, add **Read first**, and move the delivery rules into the project's `AGENTS.md` (BRF-01, BRF-04) |
| D-04 | GitHub access from Switchboard | Switchboard reads GitHub only through the fixed, read-only `gh` commands of ADR-0016; agents do all writing, and the plan's board copy still comes from agents (ADR-0010). Decided 2026-12-22; before that, Switchboard never contacted GitHub |
| D-05 | Feature name | Plan |
| D-06 | Gate labels | `phase:pl0`…`phase:pl5` for Plan inside Switchboard; other projects use `phase:gN` |
| D-07 | Where this PRD lives | `docs/plan/PRD.md` |
| D-08 | Workflow definition | In the `custom-skills` repository, as JSON (ADR-0012) |
| D-09 | Base questions | Simon's 20, plus Q-15 on paid services and running costs (21 in all) |
| D-10 | Repository template | Reuse `simonholmes001/project-template` and the `repository-bootstrap` skill |
| D-11 | Project skills | Claude Code's project skills folder now; a Codex equivalent with the Codex planner (D-02) |
| D-12 | How answers and approvals reach the planner | A plan state file (ADR-0011) |
| — | Starting agents | Agents create their own branches and worktrees (DSP-01) |
| — | Keyboard-only use and light theme | Not in Plan; they come with #41 for all of Switchboard (PUI-12) |
| — | Build order | The visual workflow, built step by step from S1 (§8) |

Still open, to be tracked as `type:decision` issues under the "Plan" epic. Open decisions are not
approved defaults.

| ID | Decision | Options |
|---|---|---|
| D-13 | A short path for small changes | (a) Every change, however small, goes through S1–S10. (b) A change inside an existing plan can start at S9 (backlog), with S1–S8 marked "not applicable: existing plan" and the same approvals |
| D-14 | Who makes the board copy when no planner session is running (PUI-11) | (a) Refresh starts a short Switchboard-owned session that runs `plan-board-copy` and ends. (b) Each plan keeps its planner session open during Build. (c) Builder agents refresh the copy when they finish |

## 10. Verified facts this PRD relies on

Read from the `tinyrobotcompany/Switchboard` repository and GitHub on 2026-12-14 (main at `c4fdb97`):

- PRD format and gate table as in `docs/PRD.md`. Backlog on organisation project 2 with `SWB-NNN` IDs.
- ADR index and template note in `docs/adr/README.md` (ADR-0001 to ADR-0009). Records are accepted on
  merge and superseded, never rewritten.
- Branch rule in `.github/scripts/check-branch-name.sh`: `<type>/<description>` with types `feature`,
  `feat`, `fix`, `chore`, `docs`, `refactor`, `test`, `ci`.
- PR title rule in `.github/scripts/check-pr-title.sh`: Conventional Commits.
- One changeset per releasable PR in `.changeset/`; docs-only PRs are exempt.
- Issue bodies: 50 of the 57 issues use the long template (Outcome, Context, Tasks, Acceptance
  criteria, Dependencies with "Blocked by", Planning, Validation, Shared delivery rules), for example
  #59. Newer ones use Outcome / Context / Acceptance criteria only (#108, #156).
- Labels in use: `epic`, `P0`, `P1`, `P2`, `phase:g0`–`phase:g5`, `type:api`, `type:backend`,
  `type:web`, `type:decision`, `type:docs`, `type:infra`, `type:qa`, `type:security`,
  `accessibility`, plus GitHub defaults.
- Project 2 fields include Status (Backlog, Ready, In Progress, Done), Priority (P0, P1, P2), Parent
  issue and Sub-issues progress. Epic #12 has 5 issues linked as native sub-issues.
- Simon's `gh` login has the `project`, `repo`, `workflow`, `admin:org` and `gist` scopes.
- The standard stack is §11 of `~/.codex/AGENTS.md`, linked from
  `custom-skills/global-instructions/AGENTS.md`. The return-format report has ten fields, defined in
  `~/.claude/CLAUDE.md`.
- The frontend already renders agent Markdown safely with `react-markdown` 10.1.0 and `remark-gfm`
  4.0.1, with tests that raw HTML is shown as text and unsafe links are inert.
- Claude Code 2.1.346 writes to a folder outside its repository only when started with `--add-dir` for
  it, and then exactly as it writes inside the repository (live check, 2026-12-14,
  `docs/contracts/plan-state.md`). codex-cli 0.177.4 offers the same `--add-dir` flag, not yet tried live.

**Not yet verified:**
- How Codex skills or prompts would package the planner (D-02, PL5).
