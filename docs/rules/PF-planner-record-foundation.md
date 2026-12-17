# PF: planner record groundwork

This release adds storage alongside existing planning behavior. Record-based planner selection and the connection
panel arrive together in the subsequent release. Existing plans continue to use their current controls.

- PF1 A successful start writes a whole JSON record outside the plan folder, under `planners/<id>.json`, with
  schemaVersion 1, the started terminal, UTC connectedAt and source `start`; file mode 0600 and directory mode 0700.
- PF2 A failed start removes its record and temporary files. A linked or unwritable records directory refuses the
  start without starting a terminal or writing through the link. Existing directory permissions are made private.
- PF3 A new plan skips ids with listed or archived records, including dangling links; it never overwrites those records.
- PF4 Archive and restore move a record with its plan; delete removes only that plan's record in the selected list.
  Existing plans without records remain usable. Linked record directories are never followed; linked records are
  refused on moves (including dangling links), and deletion removes the link only. Record destinations cannot silently overwrite
  another record. Record removal must succeed before deleting the plan, so a failed removal can be retried.
  A subsequent plan-deletion failure may leave partial plan files but never a stale record. A failed record move leaves the plan and source record together and reports failure.
- PF5 The foundation does not change planner selection: sends and archive/delete retain existing behavior even when
  a record names another terminal. No connect endpoint or frontend behavior is introduced.
- PF6 Existing per-plan locks serialize record lifecycle changes with archive, restore and delete. Distinct listed
  and archived plans with the same id do not share a record. All paths stay inside the state directory on macOS/Linux.
