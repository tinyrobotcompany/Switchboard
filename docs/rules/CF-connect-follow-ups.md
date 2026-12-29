# CF: connect follow-ups (Simon, 2026-12-21)

Three follow-ups of the connect-planner delivery (v0.69.0), shipped as one slice: #216, #217 and #220. The words
**recorded** and **running** planner mean what they mean in CP (`CP-connect-planner.md`). These rules add to CP; where
one changes a CP rule, it says which.

## Behaviours

- CF1 (#216) Every open Plan tab learns of a change to a plan's planner record at once, on the live event stream,
  without waiting for its next refresh. A connect sends the plan again with its new `plannerTerminal`, although
  `plan.json` did not change. Restore sends the plan with the planner recorded in its archived record. Archive and
  Delete announce the plan as removed (`planRemoved`), as today. A connect whose record write fails sends nothing new.
- CF2 (#217) The lock shared by every connect and record move (CP14) is held only while Switchboard checks that the
  terminal is no other plan's planner, writes the record, or moves or removes a record. Listing Switchboard's terminals
  and ending a planner happen outside it. A planner that is slow to end, or never ends, on one plan never delays a
  connect, Archive, Restore or Delete of another plan, whichever of the three slow steps (a connect's listing, a keep
  action's listing, ending a planner) is the slow one. A record move or removal itself still happens under the lock, after
  its terminal steps. CP14 still holds: two plans connecting the same terminal at once
  never both succeed, and a record being moved never escapes the uniqueness check.
  In the API and Infrastructure test fixtures, the first plan installs the shared workflow. Adding another plan must leave it untouched whether open or closed.
- CF3 (#220, changes CP1) A finished plan (every step done) offers **Connect its planner** like any other readable
  plan: when Switchboard does not know its planner, or its recorded planner is not running. It is there so Archive and
  Delete end the right terminal. A card whose plan cannot be read still never offers it, and a finished plan whose
  recorded planner runs never offers it. Once connected, a finished plan shows "Open its planner in Sessions" like
  any other plan, and focus moves to it once, as CP15 says.

## Out of scope

The Connect panel's choice of terminals (#220, second point) stays as it is in this slice. The planning screens
(the plan mode agent's work) are not changed.

## Checkpoint (Simon)

1. Open the Plan tab in two browser tabs. Connect a plan's planner in the first: the second shows it at once.
2. Archive one plan, and straight away connect or archive another: neither waits for the first.
3. A finished plan whose planner Switchboard does not know offers Connect its planner.
