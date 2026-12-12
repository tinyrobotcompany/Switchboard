---
"switchboard": patch
---
A Claude Code agent that ends its turn with work still running in the background (a shell it runs with `run_in_background`, or a background sub-agent: "1 shell still running") now shows as Working, "Background: waiting for a command it runs in the background", until that work finishes, instead of Your turn. When the agent hears back and answers, it moves to Your turn as before. A task the agent stops itself is no longer waited for.
