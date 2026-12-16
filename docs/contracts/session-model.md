# Session model contract (SWB-031)

The shared model that every log reader produces and the browser shows. It lives in
`backend/Switchboard.Domain/Sessions/` and does no I/O. Readers (SWB-032 onwards) turn log lines and hook
events into `SessionEvent`s; `Session` applies them; `Session.ToSnapshot()` is what the browser receives.

## Events

A `SessionEvent` is an envelope around one payload:

| Field | Meaning |
|---|---|
| `sessionId` | The session the line belongs to. Required. |
| `agentId` | `null` for the main session, the sub-agent id otherwise. |
| `timestamp` | From the line, when it has one. |
| `raw` | The source line, word for word. Never dropped (PRD OBS-07). |
| `payload` | One of the types below. Its JSON `type` is the name in camel case. |

| Payload | Effect |
|---|---|
| `sessionStarted` (`kind`, `workingDirectory`, `gitBranch`, `repository`) | Sets the agent kind and location. |
| `locationChanged` (`workingDirectory`, `gitBranch`, `repository`) | Moves the session or sub-agent. A session belongs to the Git repository of its latest command (Codex: the command's `workdir`, or the turn's `cwd`; Claude Code: the line's `cwd`). `repository` is that main repository, and `workingDirectory` the top of its working tree (a worktree's own folder). Without `repository`, the project comes from the path. A command outside any repository moves nothing. |
| `modelChanged` (`model`) | Sets the model. |
| `titleChanged` (`title`) | Sets the session title. |
| `messageAdded` (`role`, `text`) | Keeps the last message. Clears attention. |
| `toolCallStarted` (`toolCallId`, `toolName`, `summary`) | The latest running call is the current tool. Clears attention. |
| `toolCallFinished` (`toolCallId`, `failed`) | Ends that call. Clears attention. |
| `tokensUsed` (`usage`) | Adds an increment, never a running total. |
| `subAgentStarted` (`description`, `agentType`, `model`, `parentAgentId`, `workflowRunId`, `workflowPhase`, `workflowName`) | Describes a sub-agent. Needs `agentId`. May arrive after its first activity. `workflowName` is the name in the workflow script's `meta`, when known. |
| `subAgentResumed` | Starts a new child turn. Needs `agentId`. Clears its finished state only when newer than the recorded finish; older replayed events cannot revive it. The snapshot shape is unchanged. |
| `subAgentFinished` | Marks the sub-agent finished; clears its tool and attention. Needs `agentId`. |
| `attentionRaised` (`kind`, `detail`) | Sets attention (PRD OBS-06). `finished` and `error` end the turn, so they also end every running tool call: a command Simon interrupts never logs its output. Simon interrupting a turn (Claude `[Request interrupted by user…]`, Codex `turn_aborted`) is `finished`, not `error`: it waits for his next message. |
| `reportReceived` (`fields`) | Keeps a return-format report word for word, with its agent (PRD OBS-05). Counts as that sub-agent's activity. |
| `messageAdded` (an agent's message holding a report) | Also keeps each return-format report in it (issue #33): a block starting `AGENT:` with at least three of the format's fields (`AGENT`, `Baseline SHA / worktree`, `PR(s)`, `Diff size vs main`, `Changes`, `Tests and evidence`, `Unresolved findings`, `Cross-component requests`, `Risks and readiness`, `Questions for AiC`), each field word for word and possibly over several lines, ending at the next report, a code fence or the end of the message. A name may be in bold, and may have words after it before its colon (after a comma, in brackets, or starting with `vs` or `since`: `PR(s), merge order:`, `Diff size vs base:`), which are kept as the start of its value; `Diff size` alone is `Diff size vs main`. The format quoted with placeholders (`AGENT: <name>`) is not a report. A report is kept once: the same fields quoted again (as the AiC shows an agent's report) are the agent's. A report missing any field has `partial: true`; nothing is filled in. |
| `pullRequestOpened` (`number`, `url`) | Lists the PR once; URLs differing only in letter case or a trailing slash are the same PR. |
| `ignoredLine` (`lineType`) | A known line type Switchboard does not use. Counted. |
| `unrecognisedLine` (`reason`) | A line the reader could not interpret. Counted; the latest 50 are kept with their raw line. |
| `screenRead` (`question`, `activity`, `kind`) | What the screen of an agent Switchboard runs shows (ADR-0008), with no timestamp: it is not the agent's activity. A `question` is an attention of its `kind` (`permissionPrompt`, the default; `workflowLaunchPrompt`; `questionToSimon`; `largeWorkflowWarning`), unless the log already says the session waits for something; `activity` ("Waiting for 1 dynamic workflow to finish") is `screenActivity` in the snapshot. Each is null when not shown. |

Rules:

- Times: `startedAt` is the earliest timestamp seen and `lastActivityAt` the latest, whatever the order.
- Location: a working directory under `/.worktrees/` or `/.claude/worktrees/` gives the project
  (the part before) and the worktree path (the whole directory).
- Tokens: `total` is input + output + cache read + cache creation. `reasoning` is part of output, so it
  is not added. `totalTokens` on the session includes its sub-agents.
- Attention kinds: `permissionPrompt`, `workflowLaunchPrompt`, `questionToSimon`,
  `largeWorkflowWarning`, `error`, `finished`. `needsAttention` is true when the session or a
  sub-agent has an attention other than `finished`. A finished turn is shown (as `attention`) but does not
  need Simon (his decision of 2026-12-04: finished sessions stay in their project, out of "Needs you").
- Where each kind comes from (issues #49 and #51): `permissionPrompt` from an approval dialog on the agent's
  screen or a Codex command outside the sandbox; `workflowLaunchPrompt` from Claude Code's "Run a dynamic workflow?"
  dialog, never an ordinary permission; `questionToSimon` from Claude Code's AskUserQuestion (log and screen) or Codex's
  `request_user_input_async`, which stays open until Simon's next message, so a Codex turn that ends with it unanswered
  shows the question, not `finished`; `largeWorkflowWarning` from Claude Code's "Large workflow · /workflows to stop"
  notice below the input box; `error` and `finished` from either log.
- Payloads refuse missing values when they are created: identifiers, names, directories, models, titles,
  PR URLs and reasons must not be blank; optional values (Git branch, sub-agent type, model, parent,
  workflow run, phase and name) may be null but not blank; enum values must be known, and texts (message, tool summary,
  report value, sub-agent description) may be empty but not missing. A reader that cannot build a valid
  payload emits `unrecognisedLine` instead.
- Events for another session are refused (an argument error in the reader, not a log problem).

## Browser JSON

Serialised with `SessionContract.JsonOptions` in `Switchboard.Api`, so the domain types carry no serializer details (web defaults: camel case, enums as camel-case strings,
nulls included). [session-snapshot.example.json](session-snapshot.example.json) is a complete example
built from one sample of every payload; `SessionContractTests` (in `Switchboard.Api.Tests`) fails if the output differs from it, or if
a payload type has no sample.

Secrets are hidden on the server before any text from the logs is sent (issue #108): titles, messages, the current
tool, what an agent asks, reports, sub-agent descriptions, diagnostics lines, the screen activity and the recent
conversation. A secret is replaced by `[hidden]` (`SecretMask` in `Switchboard.Domain`); the name of an assigned secret,
such as `PASSWORD=`, is kept. The session keeps what it read, so only what is shown changes, and the logs are never
changed.

## Event stream (SWB-041, #35)

`GET /api/events` (session cookie required) is a server-sent event stream, read in the browser with
`EventSource`. Every message carries a whole session or plan, never a raw event, so the page only replaces state:

| Event | `data` | When |
|---|---|---|
| `snapshot` | JSON array of every session (the shape above) | First message of a new connection |
| `session` | JSON object of one changed session, in its latest state | After each change |
| `plan` | JSON object of one plan entry, as `GET /api/plans` lists it (#168) | Each listed plan once after the `snapshot` or a resume, then after each change |
| `planRemoved` | `{ "id": "<plan id>" }` | Each plan known to be gone once after the `snapshot` or a resume, then when a listed plan's folder goes |

- **Ids** are `<start>:<version>` on `snapshot` and `session` only. `plan` and `planRemoved` carry no id, so
  `Last-Event-ID` keeps resuming sessions; after a reconnect every plan, and every plan removed meanwhile, is sent again.
- **A `snapshot` replaces the plan list too:** the page drops every plan it holds and rebuilds the list from the `plan`
  events that follow. A server restart forgets the plans removed while it was down, so only this keeps them off the page.
- Session ids are `<start>:<version>`. `<start>` is new at each server start; `<version>` counts every change
  in the catalog, and each session keeps the version of its last change.
- **Resume:** `EventSource` reconnects with `Last-Event-ID`. When its `<start>` matches and its version is not
  ahead, the stream sends only the sessions changed since, each once and in its latest state, so a
  reconnect neither loses nor repeats a change. Otherwise (server restarted, unreadable id) it sends a new
  `snapshot`.
- **Freshness:** a line written to a log reaches the stream within 1 s at the 95th percentile
  (`EventStreamTests`).

## Older sessions (SWB-038, #72)

At start-up Switchboard reads only the logs written in the last 24 hours (PRD start-up target). Older ones load
when Simon asks, newest first, a page at a time. Both need the session cookie; the `POST` also needs
Switchboard's own `Origin` (ADR-0004).

- `GET /api/sessions/older` → `{"remaining": 37}`: how many older sessions are not loaded yet.
- `POST /api/sessions/older` → `{"loaded": 20, "remaining": 17}`: loads the next 20. Each loaded session then
  arrives on `/api/events` as a `session` message and follows live updates like a recent one.

## Recent conversation (SWB-051, #39)

`GET /api/sessions/<id>/messages` (session cookie required) → the session's own last 30 messages, oldest first:
`[{"role":"user","text":"…","at":"2026-12-08T09:00:00+00:00"}, …]` (`at` is null when the log line has no
time). A sub-agent's messages are not part of it. 404 for a session Switchboard does not show. The page reads it
when a session's details open and again whenever that session changes; the event stream does not carry it, so it
stays small.

### Background shells

`backgroundShells` is an additive snapshot array of `{ id, command }` for Claude's top-level background shells.
Commands use the same secret masking as other displayed text. Missing arrays in older snapshots mean no known shells.
`backgroundShellStarted` and `backgroundShellFinished` update this list without changing attention, foreground tools
or the reply timestamp. Repeated starts replace the matching ID; completion of an unknown ID does nothing.
Shells survive turn ends, questions and new instructions. Replaying a transcript rebuilds the list.

The sidebar orders Needs you, Your turn, Background, Working and Idle. A question takes precedence over all work;
foreground work takes precedence over Background. An agent with only background shells remains in Background
regardless of its age. Its last reply is still available in Details.
