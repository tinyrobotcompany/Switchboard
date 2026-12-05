---
"switchboard": minor
---
Add the live terminal connection for agents Switchboard started: `/api/terminals/<id>/socket` sends the current screen and then the terminal output over a WebSocket, and types the keys it receives (with the same token and origin checks as the rest of the server). The browser terminal that uses it comes next.
