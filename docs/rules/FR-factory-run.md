# FR: starting an Agent in Chief from the factory board (CF-3a)

Simon picks a ready issue on the Factory board and starts one Claude Code Agent in Chief for it, in a Switchboard-owned
terminal in the repository's folder. The Agent in Chief clarifies the issue with him, shows its workflow plan and waits
for his approval of every launch in Claude Code's own launch prompt (ADR-0017). Switchboard only starts it: it never
approves anything, never starts a run Simon did not start or approve, and never starts the sub-agents. Issues Simon
approves in a batch at A6 (ADR-0018, #244) are started by the batch starter (BS-batch-starter.md); these rules cover
single starts.

Decided by Simon on 2026-12-23 (#227): the factory's Agent in Chief is Claude Code only; a run ends when its terminal
ends; this first slice has no queue.

**Checkpoint (5 minutes):** open Factory, choose Switchboard, press **Start Agent in Chief** on a small ready issue and
confirm. Its terminal opens in Sessions, and the agent asks you about the issue before it plans. The card says the run
is going. A third start while two runs are going is refused in words.

## Starting a run (backend)

- FR1 `POST /api/factory/runs` with `{ "repo": "owner/name", "issue": N }` starts one run. Like every state-changing
  request it needs the session cookie, Host and Origin (ADR-0004); a GET or any other method starts nothing. The body
  is at most 4 KiB; a larger, unreadable or incomplete body gets 400 "Switchboard could not read the request. Reload
  the page and try again."
- FR2 Before anything is read, written or started: the repository must pass FB19 (else 400 "Name the repository as
  owner/name") and the issue must be a whole JSON number from 1 to 999999999 (else 400 "Name the issue by its number.").
  Neither ever reaches a command line except as `--repo owner/name` and the number, each one argument (FB20).
- FR3 The issue must be **Ready now**: the server reads the board again with the FB20 commands and starts nothing
  unless the issue is open and Ready there. Otherwise it gets 409: "#N is not ready: <its reason>." (FB11 to FB15), or
  "#N is not an open issue of owner/name." The page's own view is never trusted. When that board is cut short
  (FB17), nothing starts: 409 "owner/name has more than 200 open issues or pull requests, so Switchboard cannot tell
  whether #N is ready." (Simon, 2026-12-23). A failed read gets the FB21 message
  with 503, and nothing starts.
- FR4 The run's folder is the main checkout (the repository folder FB26 reads the remote from, never a worktree) of a
  folder Switchboard knows for that repository (FB2), compared without letter case. With several, the first in ordinal
  order. With none, 409 "Switchboard knows no folder of owner/name. Start a plan or an agent in it first."
- FR5 At most **two runs at once** (ADR-0017). A third start gets 409 "Two Agent in Chief runs are going. Start this
  one when one of them ends." A start for an issue that already has a run gets 409 "#N already has an Agent in Chief.
  Look in Sessions." Both are checked before anything is written or started.
- FR6 Starts happen one at a time, so two pages starting at once never make three runs or two runs for one issue. The
  FR3 read and the FR5 checks happen once the request has its turn, so a start never acts on an older view. A request
  the page gave up on while it waited its turn starts nothing.
- FR7 The Agent in Chief is **Claude Code**, started in a new Switchboard-owned terminal in the run's folder (CTL-01),
  with this fixed first message and nothing Simon or GitHub wrote in it (DSP-02):
  "You are the Agent in Chief for issue #N in owner/name. Read it with `gh issue view N --repo owner/name`, then this
  project's AGENTS.md and CLAUDE.md. Create your own branch and worktree first (branch-discipline). Clarify the issue
  with Simon before you plan, show him your workflow plan with every agent prompt, and wait for his approval of each
  launch. Never merge."
- FR8 The **run record** is `<state>/factory/runs/<terminal id>.json`, private to Simon (folder `0700`, file `0600`),
  made new and never overwritten: `schemaVersion` 1, `repository`, `issue`, `terminal`, `startedAt`. It is written
  before the terminal starts. When the start fails, Switchboard stops the terminal, since tmux may have started the agent
  before it failed; the record is removed unless the terminal is still listed (then FR9 removes it once it is gone, and
  it keeps its slot meanwhile). The answer is 500 "The Agent in Chief could not be started: <reason>". On success
  the answer is 201 `{ "terminal": "<id>" }`.
- FR9 A run is **going** while the terminal its record names is listed by Switchboard's terminal host. Once that
  terminal is gone, whether the agent finished, failed or Simon closed it, the run has ended (Simon, 2026-12-23): its
  record is removed at the next start or board read, and its slot is free. A record that cannot be read still counts
  as a going run while the terminal its file name names is listed (it is never a free slot), with no issue.
- FR10 Nothing starts on its own: no queue, no retry, no start after a run ends (ADR-0017). The only ways a run
  starts are FR1 and an issue Simon approved in a batch at A6, which the batch starter starts whenever fewer than 2
  runs are going (BS, ADR-0018, #244). No run ever starts without Simon's start or his A6 approval (DSP-04).

## The board (backend)

- FR11 The board answer (FB) gains `runs`, one `{ "issue": N, "terminal": "<id>" }` for each issue with a going run in
  that repository, in issue order (with several runs for one issue, the first terminal in ordinal order), and
  `canStart`: true when FR4 finds a folder for it. Reading them starts no process beyond the FB20 reads and the
  terminal host's own listing, the one Sessions already makes. When that listing fails, `runs` is empty and the board
  is still shown; a start then fails in words (FR8).

## The screen

- FR12 A **Ready** issue on a board whose `canStart` is true shows **Start Agent in Chief**, unless it has a going run.
  No other status shows it, and neither does a board with no folder (that board says once, above the groups:
  "Switchboard knows no folder of owner/name, so it cannot start an Agent in Chief here.").
- FR13 Pressing it asks first, on the card: "Start an Agent in Chief for #N? It will ask you about the issue before it
  plans." with **Start** and **Cancel**. Focus moves to Start; Escape or Cancel closes the question and puts focus back
  on Start Agent in Chief. Only one question is open at a time.
- FR14 While a start runs, that card's Start is unavailable (`aria-disabled`, keeping focus, FB32) and says "Starting…";
  every other card's Start Agent in Chief is unavailable too, so one start runs at a time (FR6). A board read does not
  begin while a start runs, and a start does not begin while a board read runs.
- FR15 A started run: the card says "Agent in Chief running" with **Open in Sessions**, and focus moves to Open in
  Sessions. An issue in `runs` shows the same after a refresh, with the terminal `runs` names. Open in Sessions opens
  that terminal the way a planner's Open does (#197): checked against a fresh terminal list, Sessions shows with it
  selected when it is listed; when it is not, the card says "Its Agent in Chief has ended. Refresh to start another.";
  when the list cannot be read, "Could not check its Agent in Chief. Try again.". A refusal or failure of a start is
  shown on the card, in the server's words (else "Switchboard could not start the Agent in Chief. Try again."), with
  the question closed and focus on Start Agent in Chief. A start the server took whose answer names no terminal
  shows the run with "Started, but Switchboard could not read its terminal. Refresh to open it in Sessions." and
  focus on Refresh. A board read clears these messages, and keeps focus on the control that started it; a name
  refused from the field (FB29) changes none of them. An Open in Sessions check that ends after a board read began
  does nothing.
- FR16 An issue that a batch holds (`waiting` or `starting`, BA5) is not started on its own: "#<n> is waiting in a
  batch." The batch starts it. While a batch record cannot be read (BS3), it may hold the issue, so nothing is started on
  its own: "A batch cannot be read, so #<n> cannot be started now."

## Out of scope

A queue, starting several issues at once, Codex as the Agent in Chief, stopping a run from the board (close its
terminal in Sessions), starts from "Other repository…" boards with no known folder, and anything after the Agent in
Chief starts (its workflows, its PR).
