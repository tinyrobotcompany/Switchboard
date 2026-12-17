---
"switchboard": minor
---
The server can now serve a plan's stack review to the Plan tab (`GET /api/plans/{id}/outputs/{output}`): read safely (never through a link, never waiting on a pipe, at most 1 MiB), checked by its schema and rules, and shown with secrets hidden. Fact sources that are IP addresses are refused. This is the first backend part of approving in the Plan tab; approvals themselves follow.
