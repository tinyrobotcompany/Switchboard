# Spike: session formats (SWB-030, #27)

> **Spike output.** This records what was observed on 2026-12-01 to guide the readers (SWB-031 to
> SWB-036) and the attention work (SWB-071, SWB-073). It is not a specification: production code is
> written test-first against `test/fixtures/`.

Evidence labels: **Verified** = seen in a fixture or measured. **Observed** = seen in Simon's real
logs; field names and counts only, no content read. **Unverified** = not yet seen.

## Claude Code (2.1.296 to 2.1.333)

**Files (Verified).**
- One session is `~/.claude/projects/<folder>/<sessionId>.jsonl`. `<folder>` is the working directory
  with every character other than a letter or digit replaced by `-`.
- Sub-agents are `<sessionId>/subagents/agent-<agentId>.jsonl`, each with an `agent-<agentId>.meta.json`.

**Line types (Observed).** 65,966 lines from 15 sessions and 22 sub-agents, all valid JSON, ~30 types.
Switchboard needs these:

| Type | Use | Key fields (Verified unless noted) |
|---|---|---|
| `user` | Human turns and tool results | `message.content` (text or `tool_result` blocks), `toolUseResult`, `permissionDecision`, `isSidechain`, `cwd`, `gitBranch`, `timestamp`, `uuid`, `parentUuid` |
| `assistant` | Model turns | `message.model`, `message.content` (`text`, `thinking`, `tool_use` with `id`, `name`, `input`), `message.usage` (`input_tokens`, `output_tokens`, `cache_read_input_tokens`, `cache_creation_input_tokens`) |
| `system/turn_duration` | Turn finished; `pendingBackgroundAgentCount` | Observed |
| `system/stop_hook_summary`, `system/informational`, `system/compact_boundary`, `system/away_summary` | Status lines | Verified / Observed |
| `ai-title`, `last-prompt` | Session title and last prompt | Observed / Verified |
| `pr-link` | PR opened: `prNumber`, `prRepository`, `prUrl` | Observed |
| `permission-mode`, `mode` | Current permission mode | Observed |
| `cost-state` | `modelUsage` per model with input, output, thinking and cache tokens and `costUSD` | Verified |

Every other type (`attachment`, `api-request*`, `data-flow-records`, `atis-latch`, `file-history-*`,
`queue-operation`, `session-owner`, …) is internal. Readers count these as *known, ignored*, not as
unrecognised.

**Sub-agents (Verified).**
- A parent `assistant` line has a `tool_use` named `Agent` (input: `description`, `subagent_type`,
  `prompt`). Its `id` equals the sub-agent's `.meta.json` `toolUseId`.
- The parent's matching `tool_result` carries `toolUseResult.agentId`, `status`, `description` and
  `resolvedModel`.
- `.meta.json` holds `agentType`, `description`, `model`, `spawnDepth`, `requestShape` (foreground or
  background), `finished` and, for nested agents, `parentAgentId` (Observed).
- Sub-agent lines have `isSidechain: true`, `agentId`, `cwd` and `gitBranch`. A worktree agent's `cwd`
  is its worktree.

**Hooks (Verified, headless run).**
- Every event carries `hook_event_name`, `session_id`, `transcript_path` and `cwd`.
- Tool events add `tool_name`, `tool_input`, `tool_use_id`, plus `tool_response` and `duration_ms`
  after the tool runs.
- Events from a sub-agent add `agent_id` and `agent_type`. `SubagentStop` adds `agent_transcript_path`.
- `Stop` and `SubagentStop` carry `last_assistant_message` and `background_tasks`.
- Seen: `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `Stop`, `SubagentStop`,
  `SessionEnd`.
- So hooks can be matched exactly to sessions and sub-agents through `transcript_path` and `agent_id`.

## Codex (codex-cli 0.172.0)

**Files (Verified).** `~/.codex/sessions/YYYY/MM/DD/rollout-<timestamp>-<id>.jsonl`. Each line is
`{timestamp, type, payload}`. 13,066 lines from 15 rollouts, all valid JSON (Observed).

| Type | Use | Key fields |
|---|---|---|
| `session_meta` | Session start | `cwd`, `git.branch`, `git.commit_hash`, `cli_version`, `source` (`exec`, …). Observed: `parent_thread_id`, `agent_nickname`, `agent_path` for sub-agents |
| `turn_context` | Per turn | `model`, `approval_policy`, `sandbox_policy`, `effort` |
| `response_item/message` | Messages | `role` (`developer`, `user`, `assistant`), `phase` (`commentary`, `final_answer`), `content` |
| `response_item/custom_tool_call`, `function_call` and their `*_output` | Tool calls (`exec`, …) | `name`, `input` or `arguments`, `call_id`, `status`, `output` |
| `response_item/reasoning` | Reasoning summary | Observed |
| `event_msg/task_started`, `task_complete`, `turn_aborted` | Turn lifecycle | `turn_id`, `duration_ms`, `last_agent_message`, `reason` |
| `token_usage_record`, `event_msg/token_count` | Tokens | `usage.input_tokens`, `cached_input_tokens`, `output_tokens`, `reasoning_output_tokens`, `total_tokens` |
| `response_item/agent_message`, `inter_agent_communication_metadata` | Multi-agent traffic | Observed: `author`, `recipient` |

## tmux control mode (3.8, Verified)

- Pane output arrives as `%output %<pane> <data>`. Bytes below 32 and the backslash are written as
  `\ooo` octal (`\033`, `\015\012`, `\134`). UTF-8 text passes through unchanged. The reader must
  decode octal escapes back into bytes.
- Command replies are framed by `%begin <time> <n> <flags>` … `%end` (or `%error`). `capture-pane -p -e`
  returns the screen with colours inside that frame.
- `send-keys -H <hex bytes>` delivered shell commands exactly, UTF-8 included.
- `refresh-client -C 100x30` resized the window and emitted `%layout-change`.
- Other notifications seen: `%session-changed`, `%window-renamed`, `%exit`.

## Attention signals

| Situation | Where it shows | Status |
|---|---|---|
| Turn finished, agent idle | Claude `Stop` hook. `system/turn_duration`. Codex `event_msg/task_complete` | Verified (Claude hook, Codex) / Observed |
| Sub-agent finished | `SubagentStop` hook. `.meta.json` `finished: true` | Verified |
| PR opened | Claude `pr-link` | Observed |
| Error | Claude `assistant` with `isApiErrorMessage`/`error`. Codex `turn_aborted` | Observed |
| Permission prompt waiting | Claude `Notification` hook. Terminal screen | **Unverified** (headless runs never ask) |
| Workflow launch prompt waiting | Terminal screen only (assumed) | **Unverified** |
| Question to Simon | Last assistant text ends the turn with a question | Heuristic, to be designed in SWB-071 |
| "Large workflow" warning | Terminal screen or session log | **Unverified** |

A tool on `--disallowedTools` is hidden from the model rather than refused, so this run recorded no
refusal (`permissionDecision` is present on tool results).

## Still unverified

Tracked in SWB-037 (#59).

1. **Interactive permission prompts and the `Notification` hook.** Needs an interactive session. This
   can be captured once Switchboard's tmux sessions exist (SWB-060), or by Simon in a scratch session.
2. **A Claude workflow run.** No workflow has run on this Mac yet, and this session cannot launch one.
   Capture when Simon next runs a small workflow. Until then the reader treats workflow agents like
   other sub-agents, and SWB-033 stays open for this case.
3. **Codex sub-agents.** Fields observed in real logs, but not captured in a fixture.
4. **Launch-prompt and "Large workflow" text** on screen: capture together with item 2.
