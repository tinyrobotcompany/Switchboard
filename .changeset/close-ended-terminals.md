---
"switchboard": minor
---
When an agent exits, for example after Ctrl+C, its terminal now closes at once: it leaves the overview's list and its browser tab closes (or goes back to the overview if the browser keeps the tab). Previously the finished terminal stayed open until you stopped it. An agent that cannot run at all now gives a clear message when you start it, and a start that tmux reports as failed is reported with tmux's message instead of being taken for a success.

`GET /api/terminals` no longer returns `exited`, since every listed terminal now has its agent running. The list needs Switchboard's session cookie (ADR-0004), so Switchboard's own page, updated here, is its only reader; no action is needed.
