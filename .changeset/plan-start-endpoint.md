---
"switchboard": minor
---
New plan now starts a plan: `POST /api/plans` accepts an existing folder or a new repository (its folder and `owner/name`), writes the idea to a private `start.json` and starts the planner there in a Switchboard terminal. Refusals are plain sentences. Needs the custom-skills planner that reads `start --from`.
