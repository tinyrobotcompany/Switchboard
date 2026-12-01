---
"switchboard": patch
---
Session fixtures now include Codex and tmux samples alongside the Claude Code ones, and the fixture privacy test also rejects any path that reveals the capturing machine's folder layout: only generic locations (`/Users/example/demo-project`, `capture`, `.claude`, `.codex`) are allowed.
