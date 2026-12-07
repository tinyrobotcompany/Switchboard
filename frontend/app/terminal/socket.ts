// The browser side of the terminal socket (docs/contracts/terminal-socket.md).

/** The parts of the xterm.js terminal the socket uses, so the socket can be tested without a browser. */
export interface TerminalScreen {
  readonly cols: number
  readonly rows: number
  write(data: Uint8Array): void
  onData(listener: (data: string) => void): { dispose(): void }
  onBinary(listener: (data: string) => void): { dispose(): void }
  onResize(listener: (size: { cols: number; rows: number }) => void): { dispose(): void }
}

/** `ended` is true when the agent ended, which closes its terminal (Simon, issue #24); otherwise the connection was lost. */
export type TerminalStatus = 'connecting' | 'live' | { closed: string; ended: boolean }

/**
 * Connects the screen to the terminal: what the terminal writes is drawn, what Simon types is sent as bytes and a
 * new screen size as a resize message. Returns a function that closes this view; the agent keeps running.
 */
export function openTerminal(
  WebSocketType: typeof WebSocket,
  location: { protocol: string; host: string },
  id: string,
  screen: TerminalScreen,
  onStatus: (status: TerminalStatus) => void,
): () => void {
  const scheme = location.protocol === 'https:' ? 'wss' : 'ws'
  const socket = new WebSocketType(`${scheme}://${location.host}/api/terminals/${encodeURIComponent(id)}/socket`)
  socket.binaryType = 'arraybuffer'
  onStatus('connecting')

  const send = (data: string | Uint8Array) => {
    if (socket.readyState === WebSocketType.OPEN) socket.send(data as Uint8Array<ArrayBuffer>)
  }
  const sendSize = (cols: number, rows: number) => send(JSON.stringify({ type: 'resize', columns: cols, rows }))
  const encoder = new TextEncoder()
  const subscriptions = [
    screen.onData((data) => send(encoder.encode(data))),
    // xterm.js gives some input (old mouse reports) as a string of bytes, one per character.
    screen.onBinary((data) => send(Uint8Array.from(data, (c) => c.charCodeAt(0) & 0xff))),
    screen.onResize(({ cols, rows }) => sendSize(cols, rows)),
  ]

  let open = true
  socket.onopen = () => {
    sendSize(screen.cols, screen.rows)
    onStatus('live')
  }
  socket.onmessage = (event) => {
    if (event.data instanceof ArrayBuffer) screen.write(new Uint8Array(event.data))
  }
  socket.onclose = (event) => {
    if (open) onStatus({ closed: event.reason || 'The connection to the terminal closed.', ended: event.code === 1000 })
  }

  return () => {
    open = false
    subscriptions.forEach((s) => s.dispose())
    socket.close()
  }
}
