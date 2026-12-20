# PRR: read private planner records

This increment exposes additive metadata while existing sends and stops retain their selection. The final connection UI and selection switch ship together.

- PRR1 Plan lists include plannerTerminal from the private record or null, keyed by the catalog's folder ID. Even a catalog entry with inconsistent JSON cannot select another plan's record. Agent-written files never supply that field. Readers reject links, linked parents, files over 32 KiB and malformed or non-string fields without failing the list. A valid file proves each negative fixture differs only in the rejected condition.
- PRR2 Live plan events include the same plannerTerminal metadata as the list.
- PRR3 Starting cards and the duplicate-start guard require a private source:start record with a nonfuture time within ten minutes. Their terminal and time come only from that record; agent-written start.json supplies descriptive text only. Its text remains bounded, masked and link-checked.
- PRR4 Existing sends and stops keep their prior selection until the connection flow ships. The existing foundation compatibility tests remain in force.

Paths remain scoped to the state directory, reads are bounded and non-mutating, and metadata works on macOS/Linux. Records can disappear during a read; absence is reported rather than inferred from agent files.
