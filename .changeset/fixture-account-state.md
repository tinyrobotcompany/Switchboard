---
"switchboard": patch
---
Session fixtures no longer contain the capturing account's plan, credit balance or rate-limit state: the fixture sanitiser elides `rate_limits`, `credits`, `balance`, `plan_type` and `quotaLimits`, the Codex fixture is regenerated, and the privacy test fails the build if any of these values reappears.
