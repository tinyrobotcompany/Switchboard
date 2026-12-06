---
"switchboard": minor
---
When an agent exits, for example after Ctrl+C, its terminal now closes at once: it leaves the overview's list and its browser tab closes (or goes back to the overview if the browser keeps the tab). Previously the finished terminal stayed open until you stopped it. An agent that cannot run at all now gives a clear message when you start it.
