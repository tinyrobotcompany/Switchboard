---
"switchboard": minor
---
The backend can now read a Claude Code main-session transcript line by line into the shared session model: working directory and branch, messages, tool calls with a short summary, model, token usage (counted once per message, matching Claude Code's own totals), title, pull requests, finished turns and errors. Lines it does not use are counted as ignored, and a line it cannot read is kept word for word as unrecognised instead of stopping the reader. Sub-agent lines are ignored until sub-agent support arrives.
