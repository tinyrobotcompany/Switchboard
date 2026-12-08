---
"switchboard": patch
---
Tests now lock in that agent messages shown as markdown can never run code: raw HTML stays text, and `javascript:`, `vbscript:` and `data:` links lose their target. No change in behaviour.
