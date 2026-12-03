---
"switchboard": minor
---
Secures the local server. Switchboard now listens only on 127.0.0.1, on port 4820 by default (set `Switchboard:Port` to change it). At each start it writes a new secret token to `~/.switchboard/token` (folder 0700, file 0600). The browser exchanges that token once, through `POST /api/session`, for an HttpOnly, Secure, SameSite=Strict session cookie (use Chrome), and every API request except the health check needs that cookie, including paths that reach `/api` through an encoded or doubled slash. Requests from another Host (DNS rebinding) or a foreign Origin are refused with 403, no CORS headers are ever sent, and neither secret is logged. After a restart the old token and cookie stop working, so open the new start-up link.
