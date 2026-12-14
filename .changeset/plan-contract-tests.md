---
"switchboard": patch
---
Plan's file formats now have sample files and 12 tests. The samples cover a plan answering questions, one waiting for an approval, one building with its board copy, a valid plan full of HTML and `javascript:` links that every screen must show as plain text, and one refused file per reason, such as an output path outside the plan folder or a change request with no comment. The rules a schema cannot express, such as replies acting only once and only on what the plan still waits for, are checked in one place (`.github/scripts/plan-contracts.mjs`). The privacy test now also reads formatted `.json` fixtures. No change in behaviour yet.
