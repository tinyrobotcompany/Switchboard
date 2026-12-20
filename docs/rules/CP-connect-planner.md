# CP: planner connection support

Backend prerequisite for the connection UI. Existing sends, stops and UI retain their current selection until the final switch. The recorded planner is the terminal in Switchboard’s private record; running means present in its own terminal list.

- CP4 The planner record is Switchboard's own file `<state>/planners/<plan id>.json`
  (`{ "schemaVersion": 1, "terminal", "connectedAt", "source": "start" | "connect" }`, 0600, in a folder made 0700 even when it already exists),
  outside the plan folder. Switchboard writes it when it starts a plan and when Simon connects one, through a temporary
  file and a rename, so it is never half written. Archive moves it to `<state>/archive/planners/<plan id>.json`,
  Restore moves it back, Delete removes it; a listed plan and an archived plan with the same id never share one. A new
  plan Switchboard starts never takes an id that still has a record, listed or archived.

- CP6 Answers already saved and not yet read when Simon connects are announced at once: the planner is told with the
  usual fixed line, under the usual rules (only when it waits for input, one notice at a time).

- CP8 Connecting again is allowed only while the recorded planner is not running (it ended, or Simon resumed the plan
  in another terminal); while it runs, Connect is refused with "This plan's planner is connected and running."


- CP9 (a) Checked before anything is written: the plan id is a plan of Switchboard's own (not archived, not a link), the
  terminal is one Switchboard runs now (read from its own list, never trusted from the request or from `plan.json`),
  the request is well formed (only `terminal`, a string of at most 64 characters). Any failure writes nothing.

- CP10 (b) The terminal id is matched exactly against the running list, so no id can carry a path, an option or a
  control character into tmux or the file; `planner.json` is built with the JSON writer, never by joining text.

- CP11 (c) The request body is at most 1 KiB, and Switchboard stops reading past it; a connection file over 32 KiB, a
  link, or unreadable is treated as no record (never followed, never an error in the list), and so is every file in
  a `planners` folder that is a link: Switchboard never reads, writes or deletes through it.

- CP12 (d) Times are recorded in UTC (ISO 8601); paths are built with `Path.Combine`. Local-time display belongs to the following UI change.

- CP13 (e) A failed write (disk full, no permission) leaves no `planner.json` and no temporary file, and answers 500
  with "Switchboard could not record the planner. Try again."; the plan is unchanged. When Switchboard cannot read its
  own list of terminals, Connect answers 503 with "Switchboard could not read its terminals. Try again." and writes
  nothing.

- CP14 (f) Connect runs under the plan's lock, shared with sends, archive, restore and delete, so two connects, or a
  connect during a delete, never interleave: a connect waiting behind a delete answers 404 and makes nothing. The check
  that a terminal is not already the recorded planner of another plan, listed or archived, and the write, run under one lock shared
  by every connect and record move between the listed and archived sets, so a moving record cannot escape the uniqueness scan and two plans connecting the same terminal at once never both succeed; the second is refused with
  "That terminal is already the planner of another plan."

- CP16 A plan still starting is never connected: while the record Switchboard wrote when it started the plan
  (`source` "start") is under a minute old by its own `connectedAt` (a
  time in the future counts as not starting) and its terminal is not listed yet, Connect is refused (409) with "This
  plan is still starting. Try again in a moment.", so a planner not listed yet is never replaced.
