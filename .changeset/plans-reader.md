---
"switchboard": patch
---
Switchboard can now read the plans in its state folder: each `plan.json` is size-limited, checked against the plan state schema and its rules, and has secrets hidden before use. Nothing shows them yet; the plan API follows in the next release.
