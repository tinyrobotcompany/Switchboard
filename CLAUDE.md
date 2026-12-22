# Switchboard: repository instructions for Claude

Simon's central instructions (`~/.claude/CLAUDE.md`, which imports `~/.codex/AGENTS.md`) apply here in
full. This file never overrides them, except on the specific points listed below. Each point was agreed
by Simon first and names the date and the record of that agreement. A point not listed here is not an
exception: add one only after Simon agrees to it.

## Agreed exceptions

### 1. The factory's Agent in Chief launches its approved workflows (Simon, 2026-12-22, ADR-0017)

**Who it covers.** Only an Agent in Chief session that Switchboard's coding factory started, recognised by
the marker the factory sets when it starts the session (chosen in CF-3 and named here when it is). A
session without that marker is not covered, even when asked to act as Agent in Chief.

**Not yet in effect.** The way Claude Code lets these sessions launch without a prompt is chosen and
agreed with Simon when the launch is built (CF-3). Until then, and if no such way exists, every launch
still asks, as the central rules require.

**What it replaces, for those sessions only:**
- the rule that Simon approves each workflow launch in Claude Code's launch prompt;
- the rule to keep `"ask": ["Workflow"]` and to add no `Workflow` allow rule. The session never changes
  any settings file itself; only the mechanism Simon agreed in CF-3, set by Switchboard at launch, may do so.

**What it requires:**
- The Agent in Chief first clarifies the issue with Simon. It asks its questions and shows its workflow
  plan (phases, agents, models, every agent prompt and the delivery checkpoint), and Simon approves it in
  Switchboard.
- It launches only the workflows in that approved plan. A change to the plan needs Simon's approval again.
- Everything else in the central instructions applies to it unchanged.
