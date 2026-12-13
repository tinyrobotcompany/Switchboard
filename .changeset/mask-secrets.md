---
"switchboard": minor
---
Secrets in what agents wrote are now hidden. API keys (OpenAI, Anthropic, GitHub, AWS, Azure), bearer tokens, JWTs, private key blocks and the values of `password=` / `secret:` style settings show as `[hidden]` on cards, in the sidebar, in Details and in the recent conversation, so a screen share never shows them. The server hides them before the text reaches the browser. The logs are never changed, and the live terminal still shows the agent's own screen as it is.
