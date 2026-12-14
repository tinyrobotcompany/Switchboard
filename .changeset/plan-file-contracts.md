---
"switchboard": patch
---
Plan's file formats are now written down (`docs/contracts/plan-state.md`, `board-copy.md`, three JSON Schemas) with fixture files and tests that every later Plan feature builds on. Simon's replies from the Plan tab will each be their own file, created once, so a double click can never approve twice (ADR-0013), and each workflow version is kept once beside the plans (ADR-0014). No change in behaviour yet.
