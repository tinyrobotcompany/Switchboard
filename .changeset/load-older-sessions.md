---
"switchboard": minor
---
Sessions older than the last 24 hours can now be loaded on request, newest first, 20 at a time, without slowing start-up: `GET /api/sessions/older` says how many remain and `POST /api/sessions/older` loads the next page. Loaded sessions then follow live updates like recent ones. The sidebar's "Earlier" section that uses it follows in the next change.
