---
"switchboard": minor
---
The left panel now shows at a glance which agents are working. An open agent says **Working** or **Idle** next to its name, and a closed session is greyed out. A session counts as working from the moment it gets a prompt until its turn ends, including while it thinks or writes between tool calls (shown as "Thinking…"); before, it flickered to idle between tool calls. The session shown in the main panel is also easier to spot: its line is tinted, with a thick accent bar and its name in the accent colour.
