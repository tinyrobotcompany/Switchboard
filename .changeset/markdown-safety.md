---
"switchboard": patch
---
Tests now lock in that agent messages shown as markdown can never run code: raw HTML is shown as its text, and `javascript:`, `vbscript:` and `data:` links stay links that go nowhere. No change in behaviour.
