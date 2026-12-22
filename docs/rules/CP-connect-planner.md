# CP: connect its planner (Simon, 2026-12-17)

A plan started by hand in a terminal has no `start.json`, so Switchboard does not know which terminal is its planner:
answers sent from the Plan tab are saved but the planner is never told, and Archive or Delete leave the planner running.
Switchboard never trusts the terminal the planner wrote in `plan.json` (an agent could name another agent's terminal),
so Simon picks it, once.

Two words are used below. The **recorded** planner is the terminal in Switchboard's own planner record for the plan
(CP4), written when Switchboard starts a plan or when Simon connects one. A recorded planner is **running** when that terminal
is in Switchboard's own list of terminals now.

## Behaviours

- CP1 A plan card offers **Connect its planner** when the plan has no recorded planner, or its recorded planner is not
  running. A card whose recorded planner runs never offers it, and neither does a card whose plan cannot be read (it says
  "Could not be read"; Connect would only answer that the plan is not there). `GET /api/plans` gives every plan `plannerTerminal`: the
  recorded planner, even when it has ended, or null. The Plan tab treats a missing `plannerTerminal` (an older
  Switchboard) as null; any other value that is not a string makes the list unreadable, like any malformed entry.
- CP2 Connect its planner opens a panel on the card listing the agents running now in Switchboard's own terminals,
  each as its agent, folder and start time ("Claude Code in Switchboard, started Dec 17, 2026, 07:15"). Nothing is chosen for Simon.
- CP3 When the terminal the planner wrote in `plan.json` is among them, it is listed first and marked "The plan names
  this one", but it is still not chosen: Simon picks, then confirms with **Connect**.
- CP4 The planner record is Switchboard's own file `<state>/planners/<plan id>.json`
  (`{ "schemaVersion": 1, "terminal", "connectedAt", "source": "start" | "connect" }`, 0600, in a folder made 0700 even when it already exists),
  outside the plan folder. Switchboard writes it when it starts a plan and when Simon connects one, through a temporary
  file and a rename, so it is never half written. Archive moves it to `<state>/archive/planners/<plan id>.json`,
  Restore moves it back, Delete removes it; a listed plan and an archived plan with the same id never share one. A new
  plan Switchboard starts never takes an id that still has a record, listed or archived.
- CP5 From then on that terminal is the plan's recorded planner wherever Switchboard needs one: told after a send, ended
  on Archive or Delete, shown as "Open its planner in Sessions", marked as a planner in Sessions, and sent in the live
  plan updates as in `GET /api/plans`.
- CP6 Answers already saved and not yet read when Simon connects are announced at once: the planner is told with the
  usual fixed line, under the usual rules (only when it waits for input, one notice at a time).
- CP7 A send to a plan with no recorded planner says so and how to fix it, both in the answer and on the answer form's
  screen and the approval review's screen after Send: "Saved. Switchboard does not know this plan's planner: connect it
  from the plan's card." A plan
  whose recorded planner is not running still gets "Saved. Its planner has ended: start it again to read them."
- CP8 Connecting again is allowed only while the recorded planner is not running (it ended, or Simon resumed the plan
  in another terminal); while it runs, Connect is refused with "This plan's planner is connected and running."

## Boundaries (checklist a–f, and the form checklist)

- CP9 (a) Checked before anything is written: the plan id is a plan of Switchboard's own (not archived, not a link), the
  terminal is one Switchboard runs now (read from its own list, never trusted from the request or from `plan.json`),
  the request is well formed (only `terminal`, a string of at most 64 characters). Any failure writes nothing.
- CP10 (b) The terminal id is matched exactly against the running list, so no id can carry a path, an option or a
  control character into tmux or the file; `planner.json` is built with the JSON writer, never by joining text.
- CP11 (c) The request body is at most 1 KiB, and Switchboard stops reading past it; a connection file over 32 KiB, a
  link, or unreadable is treated as no record (never followed, never an error in the list), and so is every file in
  a `planners` folder that is a link: Switchboard never reads, writes or deletes through it.
- CP12 (d) Times are recorded in UTC (ISO 8601) and shown in local time; paths are built with `Path.Combine`.
- CP13 (e) A failed write (disk full, no permission) leaves no `planner.json` and no temporary file, and answers 500
  with "Switchboard could not record the planner. Try again."; the plan is unchanged. When Switchboard cannot read its
  own list of terminals, Connect answers 503 with "Switchboard could not read its terminals. Try again." and writes
  nothing. When it cannot list its listed or archived planner records folder, or cannot tell whether one
  exists (a folder above it cannot be entered), Connect answers 503 with "Switchboard could not read its planner
  records. Try again." and writes nothing: only a folder that is not there is an empty one. A single record file that
  cannot be read stays no record (CP11).
- CP14 (f) Connect runs under the plan's lock, shared with sends, archive, restore and delete, so two connects, or a
  connect during a delete, never interleave: a connect waiting behind a delete answers 404 and makes nothing. The check
  that a terminal is not already the recorded planner of another plan, listed or archived, and the write, run under one lock shared
  by every connect and record move between the listed and archived sets, so a moving record cannot escape the uniqueness scan and two plans connecting the same terminal at once never both succeed; the second is refused with
  "That terminal is already the planner of another plan."
- CP15 (form) The panel is a group of choices named "Which terminal is this plan's planner?". When it opens, focus moves
  to its first choice. Cancel and Escape close it and return focus to Connect its planner, except while a connection is being saved: dismissal and changing the choice are disabled until it finishes. After a successful Connect
  it closes and focus moves to the card's main action: "Answer questions" when the plan waits for answers, otherwise
  "Open its planner in Sessions", whatever the plan's state. The focus moves once: on the first list read that shows
  the plan with the terminal Simon chose as its recorded planner (a read that began before the connect may still show
  none, or, on a reconnect, the old planner that ended), and never on a later
  read; it is dropped if the plan leaves the list. Connect is disabled until a terminal is chosen
  and while it sends, so a double click connects once. If the chosen terminal ends while the panel is open, the list
  drops it and the choice is cleared. A refusal is shown in the panel (role alert), which stays open with the choice
  kept. While Switchboard's terminals cannot be read, the panel says so and offers no choice.
- CP16 A plan still starting is never connected: while the record Switchboard wrote when it started the plan
  (`source` "start") is under a minute old by its own `connectedAt` (a
  time in the future counts as not starting) and its terminal is not listed yet, Connect is refused (409) with "This
  plan is still starting. Try again in a moment.", so a planner not listed yet is never replaced.
- CP17 Nothing in the plan folder is trusted to choose a planner or a time: `plan.json`, `start.json`, any other file
  there, and their timestamps are written or changeable by the agent. Starting cards also take their terminal and start time from a private start record; without one they are not listed as a Switchboard start. Only Switchboard's own records outside the plan
  folder choose which terminal is told or ended. A plan that has only a `start.json` (started before this change) has
  no recorded planner and offers Connect its planner once.
- CP18 Archive and Delete on the card of a plan with no recorded planner cannot end its planner, and say so in their
  confirmation: "Switchboard doesn't know this plan's planner. End it yourself in Sessions first." (Simon, option A,
  2026-12-17). This includes Delete in the archived list: its metadata comes from the archived private record, never
  a listed record with the same id. Missing metadata means unknown; malformed metadata makes the list unreadable.
  Nothing the agent wrote is used to find it.
