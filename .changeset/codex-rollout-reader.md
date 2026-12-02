---
"switchboard": minor
---
Reads Codex rollout logs (`~/.codex/sessions/…/rollout-*.jsonl`) into the shared session model, line by line: where the session runs and on which Git branch, the model, user and assistant messages, tool calls with a short summary and whether they failed, per-turn token use (cached input counted separately), and when a turn finishes or is aborted. Codex's internal lines are counted as ignored; lines it cannot read are kept as unrecognised instead of stopping the reader. Nothing is shown in the browser yet: file discovery and following come next.
