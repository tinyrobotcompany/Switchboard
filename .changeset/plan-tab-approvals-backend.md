---
"switchboard": minor
---
Plan approvals move to the Plan tab, backend part: the server now serves a plan's stack review (`GET /api/plans/{id}/outputs/{output}`), checked by its schema and rules, with secrets hidden, and accepts approve, request changes and comments (on the whole review or one row) for the approval a plan waits for. A decision acts once; comments may be many. Fact sources that are IP addresses are refused. The Plan tab's buttons and table follow in the UI part.
