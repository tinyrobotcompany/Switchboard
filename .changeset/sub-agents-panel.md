---
"switchboard": minor
---
Claude Code sub-agents and workflow runs are now shown. A Claude Code agent's pane has a Sub-agents tab listing each sub-agent of the Agent tool and each agent of a dynamic workflow, grouped by workflow run with its name and phase. Each one says whether it needs you, is working (and what it runs), is idle or is done, with its type, model and tokens. The Details of any Claude Code session shows the same list. Switchboard reads them from each session's `subagents/` logs; sub-agents of older sessions appear once those sessions are loaded.
