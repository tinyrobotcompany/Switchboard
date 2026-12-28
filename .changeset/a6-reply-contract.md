---
"switchboard": minor
---
Add the A6 batch reply format: a reply `approveBatch` carries the issues Simon chose, in his order (1 to 20). Under workflow standard 4 or later, A6 can no longer be given by a plain approve. `node scripts/demo-a6-plan.mjs --repository owner/name --folder <clone>` writes a demo plan waiting at A6 into your Switchboard, to try the A6 picker before plan mode publishes standard 4. No setup changes are needed.
