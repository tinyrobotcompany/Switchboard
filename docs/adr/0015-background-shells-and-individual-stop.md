# 0015. Background shells are separate from an agent's turn

## Status

Accepted product behavior by Simon, 2026-12-14: a separate Background group, each shell with its own Stop button.

## Context

Re-emitting background shells as foreground tools after a turn ends clears its finished state. The sidebar then hides agents waiting for Simon under Working. A shell can run while its agent waits for instructions or an approval.

## Decision

Track shell IDs and commands separately from foreground tools and attention. Completion, failure and successful stops remove only the matching shell. Turn end and new messages do not erase shells. Needs you takes priority, followed by active foreground work; a finished agent with shells belongs to Background, without an idle timeout. Its shells remain visible when the agent needs attention or starts another turn.

The Stop button targets a shell in a Switchboard-owned Claude terminal. It uses Claude's native `/tasks <id>` dialog and its stop key, verified with a disposable shell in Claude Code 2.1.346. It never uses a guessed process ID or ends the agent. Refuse when input is nonempty, a dialog is open, the agent is busy, the shell is not known to that session, or the expected shell dialog cannot be verified. Reject overlapping browser input with a visible reconnect message, so it cannot be replayed into a changed dialog. Reject unsupported screens. Display failures rather than claiming success. No automatic answers or approval shortcuts are introduced.

## Alternatives

- Keep background shells under Working: hides the difference that caused this report.
- Treat every finished turn as idle: hides long-running shells.
- Kill processes by command text or PID inferred from task IDs: insufficient ownership evidence.
- Ask the model to stop the task: incurs model work and cannot guarantee the requested operation.

## Consequences

The session contract gains an optional backgroundShells list. Existing consumers can ignore it. Claude UI changes can disable the Stop action until its adapter is updated; failures remain visible. Agents controlled simultaneously from an external terminal remain a concurrency limitation of terminal-based control.

## Validation

Regression tests cover transcript replay through session state, sidebar precedence, multiple shells, natural completion, failed stop, input guards and the Stop UI. A disposable native session verifies task selection and stopping without ending its agent. Live user agents are not test fixtures.

## Review trigger

A stable Claude task-control API becomes available, or its task dialog changes.

The native detail screen does not expose a task ID. If multiple active shells share the same command after whitespace normalization, Stop refuses the ambiguous selection and directs the user to `/tasks`; uniqueness is checked again before the stop key. Raw commands stay inside domain/application control verification, while snapshots remain secret-masked.
