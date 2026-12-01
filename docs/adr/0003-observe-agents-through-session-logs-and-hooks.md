# 0003. Observe agents through session logs and hooks

## Status

Accepted (on merge of the pull request that adds this record).

## Context

Switchboard must show what every agent is doing, including sub-agents, which never have a terminal
of their own. It must do this for sessions it did not start too (PRD OBS-01 to OBS-07). Claude Code
and Codex both save structured session logs on disk. Claude Code can also run hook commands on events
such as `Notification` and `Stop`. The log schemas are internal to each tool and may change.

## Decision

- **Primary source: the session logs.**
  - Claude: `~/.claude/projects/<slug>/<session>.jsonl`, plus `<session>/subagents/agent-*.jsonl` and
    `.meta.json`.
  - Codex: `~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl`.
  - Files are followed incrementally: byte offset, `fs.watch` with a polling fallback, and partial-line
    buffering.
- **Pure parsers.** One reader per tool turns raw lines into events of one shared session model
  (SWB-031). Unknown fields and unknown line types are kept as "unrecognised" events. They never throw
  (OBS-07).
- **Fast attention signal: Claude Code hooks.** A small hook command posts the event JSON to
  `http://127.0.0.1:<port>/hooks/claude` with the Switchboard token (ADR-0004). Hooks only speed up
  detection. If no hook arrives, the logs remain the source of truth. Installing hooks changes Simon's
  machine-wide `~/.claude/settings.json`, so it is a separate, explicitly approved step (decision issue).
- **Codex attention:** derived from its rollout log, plus Codex's `notify` setting if the spike shows
  it is useful (decision issue).
- **Fixtures, not guesses.** Parsers are built test-first against sanitised samples captured from real
  sessions in the G1 spike. Secrets, personal data and customer content are removed before anything is
  committed.
- Switchboard **only reads** agent logs. It never writes to `~/.claude` or `~/.codex`, except the
  approved hook settings.

## Alternatives considered

- **Screen-scraping the terminal only:** works only for Switchboard-owned sessions, misses sub-agents
  and is fragile. Rejected as a primary source. Terminal text is still used for prompts that the logs
  don't record (ADR-0005).
- **Hooks only:** no history, no sub-agent detail, and Claude only. Rejected.
- **Claude Code's own APIs or SDK:** don't cover interactive sessions or Codex. Rejected for v1.
- **Do nothing:** no observation. Rejected.

## Consequences

- Positive: covers every session (owned or not), sub-agents, history and both tools.
- Negative: depends on undocumented log formats.
- Risks: a format change silently breaks parsing. Mitigated by the "unrecognised" events being counted
  and shown in a diagnostics panel, version-tagged fixtures, and a parser test per fixture.

## Implementation plan

SWB-030 (spike and fixtures), SWB-031 (session model), SWB-032 to SWB-036 (readers, discovery,
reports), SWB-070 (hook receiver and installer).

## Validation

- Each reader has a passing test per sanitised fixture.
- The "unrecognised" count is zero on the fixture set.
- Freshness is under 1 second (p95) end to end.

## Review trigger

A new Claude Code or Codex release changes its log format (the unrecognised count rises), or an
official observation API appears.
