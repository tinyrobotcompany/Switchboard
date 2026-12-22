# Switchboard: repository instructions for Claude

Simon's central instructions (`~/.claude/CLAUDE.md`, which imports `~/.codex/AGENTS.md`) apply here in
full. This file never overrides them, except on the specific points listed below. Each point was agreed
by Simon first and names the date and the record of that agreement. A point not listed here is not an
exception: add one only after Simon agrees to it.

## Agreed exceptions

### 1. The factory's Agent in Chief launches its approved workflows (Simon, 2026-12-22, ADR-0017)

Applies only to an Agent in Chief session that Switchboard's coding factory started. It replaces only the
central rule that each workflow launch needs Simon's approval in Claude Code's launch prompt.

- The Agent in Chief first clarifies the issue with Simon. It asks its questions and shows its workflow
  plan (phases, agents, models, every agent prompt and the delivery checkpoint), and Simon approves it in
  Switchboard.
- After that approval, it launches the approved workflows without a launch prompt for each one. A change
  to the approved plan needs Simon's approval again.
- Everything else in the central instructions still applies to it unchanged.
