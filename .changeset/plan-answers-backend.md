---
"switchboard": minor
---
Plan replies: Switchboard now saves Simon's answers from the Plan tab (`POST /api/plans/{id}/replies`) as reply files the planner reads, all for the plan revision he saw, written whole or not at all, and tells the planner with one fixed line once it waits for input, never at a permission prompt.
Plans can also be archived, restored and deleted (`/api/plans/{id}/archive`, `/api/plans/archived/{id}/restore`, `DELETE /api/plans/{id}`): only the plan's own folder in Switchboard's state changes, never the project folder, and a running planner is ended first.
