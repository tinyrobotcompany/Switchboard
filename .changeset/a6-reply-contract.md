---
"switchboard": minor
---
Add the A6 batch reply format: a reply `approveBatch` carries the issues Simon chose, in his order (1 to 20). Under workflow standard 4 or later, A6 can no longer be given by a plain approve, even when Switchboard cannot read the plan's workflow copy. `node scripts/demo-a6-plan.mjs --repository owner/name --folder <clone>` writes a demo plan waiting at A6 into your Switchboard. The demo plan can only get past A6 once the A6 batch endpoint and picker are added (the next two changes); until then, delete it in the Plan tab. No setup changes are needed.
