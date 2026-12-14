---
"switchboard": patch
---
Plan's file formats now have sample files and 15 tests. The samples cover a plan answering questions, one waiting for an approval, a valid plan full of HTML and `javascript:` links that every screen must show as plain text, and one refused file per reason, such as an output path outside the plan folder or a change request with no comment. The rules a schema cannot express are checked in one place (`.github/scripts/plan-contracts.mjs`): steps start in order, S3 ends only when every base question is answered, and a reply acts only once, only on the step, question or output the plan waits for. The privacy test now also reads formatted `.json` fixtures. No change in behaviour yet.
