---
"switchboard": minor
---
The backend can now serve the web page itself. Set `Switchboard:UiRoot` to the exported UI (`frontend/out`, made by `next build`) and the page loads from Switchboard, with no network needed. Every response carries the ADR-0004 Content Security Policy, allowing the page's own inline scripts by hash only, plus `X-Content-Type-Options: nosniff` and `Referrer-Policy: no-referrer`. Paths that try to leave the UI folder and dot files are refused. A configured folder that does not exist stops the start with a clear message; after rebuilding the UI, restart the server.
