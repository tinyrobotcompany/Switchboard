import { describe, expect, test } from 'vitest'
import { openTerminal, type TerminalScreen, type TerminalStatus } from '../app/_terminal/socket'

class FakeSocket {
  static readonly OPEN = 1
  static instances: FakeSocket[] = []
  readyState = 0
  binaryType = 'blob'
  sent: (string | Uint8Array)[] = []
  closed = false
  onopen: (() => void) | null = null
  onmessage: ((event: { data: unknown }) => void) | null = null
  onclose: ((event: { code: number; reason: string }) => void) | null = null
  constructor(public url: string) { FakeSocket.instances.push(this) }
  send(data: string | Uint8Array) { this.sent.push(data) }
  close() { this.closed = true }
  open() { this.readyState = FakeSocket.OPEN; this.onopen?.() }
}

function fakeScreen() {
  const listeners = { data: [] as ((d: string) => void)[], binary: [] as ((d: string) => void)[], resize: [] as ((s: { cols: number; rows: number }) => void)[] }
  const disposed: string[] = []
  const subscribe = <T>(name: keyof typeof listeners, list: T[]) => (listener: T) => {
    list.push(listener)
    return { dispose: () => disposed.push(name) }
  }
  const screen = {
    cols: 120,
    rows: 40,
    written: [] as Uint8Array[],
    write(data: Uint8Array) { this.written.push(data) },
    onData: subscribe('data', listeners.data),
    onBinary: subscribe('binary', listeners.binary),
    onResize: subscribe('resize', listeners.resize),
  }
  return { screen: screen satisfies TerminalScreen, listeners, disposed }
}

function start(id = 'abc-123', location = { protocol: 'http:', host: '127.0.0.1:4820' }) {
  FakeSocket.instances = []
  const { screen, listeners, disposed } = fakeScreen()
  const statuses: TerminalStatus[] = []
  const close = openTerminal(FakeSocket as unknown as typeof WebSocket, location, id, screen, (s) => statuses.push(s))
  return { socket: FakeSocket.instances[0], screen, listeners, disposed, statuses, close }
}

describe('openTerminal', () => {
  test('connects to the terminal socket of this Switchboard, with the id encoded', () => {
    const { socket, statuses } = start('a/b c')

    expect(socket.url).toBe('ws://127.0.0.1:4820/api/terminals/a%2Fb%20c/socket')
    expect(socket.binaryType).toBe('arraybuffer')
    expect(statuses).toEqual(['connecting'])
  })

  test('once open, it sends the size of the screen and says it is live', () => {
    const { socket, statuses } = start()

    socket.open()

    expect(socket.sent).toEqual([JSON.stringify({ type: 'resize', columns: 120, rows: 40 })])
    expect(statuses).toEqual(['connecting', 'live'])
  })

  test('what the terminal writes is drawn on the screen byte for byte', () => {
    const { socket, screen } = start()
    socket.open()

    socket.onmessage?.({ data: new Uint8Array([27, 91, 72, 0xc3, 0xa9]).buffer })

    expect(screen.written).toEqual([new Uint8Array([27, 91, 72, 0xc3, 0xa9])])
  })

  test('typed text is sent as UTF-8 bytes, and binary input byte for byte', () => {
    const { socket, listeners } = start()
    socket.open()

    listeners.data[0]('é\r')
    listeners.binary[0]('\x1b[M\xff')

    expect(socket.sent.slice(1).map((b) => Array.from(b as Uint8Array))).toEqual([[0xc3, 0xa9, 13], [27, 91, 77, 0xff]])
  })

  test('a new screen size is sent as a resize message', () => {
    const { socket, listeners } = start()
    socket.open()

    listeners.resize[0]({ cols: 80, rows: 24 })

    expect(socket.sent.slice(1)).toEqual([JSON.stringify({ type: 'resize', columns: 80, rows: 24 })])
  })

  test('nothing is sent before the socket is open', () => {
    const { socket, listeners } = start()

    listeners.data[0]('ls\r')
    listeners.resize[0]({ cols: 80, rows: 24 })

    expect(socket.sent).toEqual([])
  })

  test('when the socket closes, the page says why, with the reason from Switchboard', () => {
    const { socket, statuses } = start()
    socket.open()

    socket.onclose?.({ code: 1000, reason: 'The terminal ended.' })

    expect(statuses.at(-1)).toEqual({ closed: 'The terminal ended.', ended: true })
  })

  test('a socket closed without a reason, as when the terminal is not found, still says so', () => {
    const { socket, statuses } = start()

    socket.onclose?.({ code: 1006, reason: '' })

    expect(statuses.at(-1)).toEqual({ closed: 'The connection to the terminal closed.', ended: false })
  })

  test('closing stops listening to the screen and closes the socket, leaving the agent running', () => {
    const { socket, disposed, close, statuses } = start()
    socket.open()

    close()
    socket.onclose?.({ code: 1000, reason: 'Closed.' })

    expect(socket.closed).toBe(true)
    expect(disposed.sort()).toEqual(['binary', 'data', 'resize'])
    expect(statuses).toEqual(['connecting', 'live']) // No status after the page closed it.
  })

  test('over https the secure scheme is used', () => {
    const { socket } = start('x', { protocol: 'https:', host: 'localhost:4820' })

    expect(socket.url).toBe('wss://localhost:4820/api/terminals/x/socket')
  })

  test('a message that is not binary is ignored', () => {
    const { socket, screen } = start()
    socket.open()

    socket.onmessage?.({ data: 'text' })

    expect(screen.written).toEqual([])
  })
})
