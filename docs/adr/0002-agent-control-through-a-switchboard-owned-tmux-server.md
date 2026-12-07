# 0002. Agent control through a Switchboard-owned tmux server

## Status

Accepted (on merge of the pull request that adds this record).

## Context

Simon wants everything controlled from the web app: start agents, see their full terminal, type into
them and stop them (PRD CTL-01 to CTL-05). Another program can only send input to a terminal session
it controls. Agents started in Ghostty or iTerm cannot be driven from outside. Agents must also survive
a Switchboard restart.

## Decision

- Switchboard runs agents in **its own tmux server**, on a separate socket: `tmux -L switchboard`. It
  never touches Simon's default tmux server.
- **Start:** `tmux -L switchboard new-session -d -s <id> -c <project> -x <cols> -y <rows> <command>`.
  The command is `claude` or `codex`. Arguments are passed as an argument array, never through a shell
  string.
- **Output:** one tmux control-mode client (`tmux -L switchboard -C attach`) per open terminal view.
  Switchboard parses its `%output` notifications and forwards the bytes over the WebSocket. When a view
  opens, the current screen is sent first (`capture-pane -e -p`).
- **Input:** keystrokes from the browser are sent with `send-keys -H`, hex-encoded, so no character is
  interpreted by a shell or tmux key-name parsing.
- **Resize:** `resize-window` follows the browser terminal's size.
- **Adoption:** on start-up, Switchboard lists existing sessions on the `switchboard` socket and
  re-attaches. Agents keep running when Switchboard stops.
- **External sessions:** agents started outside Switchboard are observed through their logs only
  (ADR-0003) and shown read-only (CTL-05). Simon can continue one in Switchboard (his review of 2026-12-06,
  point 3): Switchboard starts a new terminal running `claude --resume <id>` or `codex resume <id>` in the folder
  the session was started in. The session id is checked to be a UUID of a session Switchboard shows and is passed as
  its own argument; the external process itself is never attached to.
- Simon can always run `tmux -L switchboard attach -t <id>` from a normal terminal (CTL-04).
- **Agent exit (Simon, 2026-12-06, issue #24):** when an agent exits, for example after Ctrl+C, its tmux
  session closes at once, it leaves the terminal list and its terminal leaves the page. Its last screen is not
  kept; the conversation itself stays in the agent's logs and can be resumed. This replaces the interim
  rule of keeping finished sessions open until Simon stops them.

## Alternatives considered

- **node-pty (spawning a pseudo-terminal directly):** simpler streaming, but it's a native module,
  agents die with the Switchboard process, and Simon can't attach from a normal terminal. Rejected.
- **Polling `capture-pane`:** simple, but loses scrollback and colours between polls and adds latency.
  Rejected for streaming; it is used only for the first screen.
- **Simon's default tmux server:** risks interfering with his own sessions. Rejected.
- **Do nothing (read-only dashboard):** misses goal 3. Rejected.

## Consequences

- Positive: agents survive restarts, there are no native modules, and Simon keeps a terminal escape
  hatch.
- Negative: tmux becomes a runtime requirement (3.8+), and control-mode output needs a careful parser.
- Risks: control-mode escaping bugs. Mitigated by unit tests on recorded control-mode transcripts and
  an integration test against a real tmux server running `cat`/`printf`, never a real agent.

## Implementation plan

SWB-060 (tmux adapter and lifecycle), SWB-061 (terminal bridge), SWB-062 (new-agent dialog), SWB-063
(read-only external sessions).

## Validation

- An integration test starts `sh`, types `echo hi`, and sees `hi` in the stream.
- An agent survives a Switchboard restart.
- Measured keystroke round trip is under 100 ms (p95).

## Review trigger

tmux control mode changing incompatibly, or Claude Code or Codex offering a supported remote-control
API.
