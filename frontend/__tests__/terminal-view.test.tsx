import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import TerminalView from '../app/_terminal/TerminalView'

/** The terminal as the page shows it: chosen in the sidebar, so it is visible. */
function View({ visible = true, onEnded = () => {} }: { visible?: boolean; onEnded?: () => void }) {
  return <TerminalView id="6f1c" title="Codex · Voxa" visible={visible} onEnded={onEnded} />
}

const xterm = vi.hoisted(() => ({
  terminals: [] as { options: Record<string, unknown>; openedIn: HTMLElement | null; disposed: boolean; focused: boolean; addons: unknown[]; pasted: string[] }[],
  fits: 0,
  webgl: [] as { disposed: boolean; lost?: () => void }[],
  webglFails: false,
  webglActivationFails: false,
  fontLoads: [] as string[],
}))

vi.mock('@xterm/xterm', () => ({
  Terminal: class {
    cols = 100
    rows = 30
    openedIn: HTMLElement | null = null
    disposed = false
    focused = false
    addons: unknown[] = []
    pasted: string[] = []
    constructor(public options: Record<string, unknown>) { xterm.terminals.push(this) }
    loadAddon(addon: unknown) {
      if (xterm.webglActivationFails && xterm.webgl.includes(addon as never)) throw new Error('WebGL could not start')
      this.addons.push(addon)
    }
    open(element: HTMLElement) { this.openedIn = element }
    focus() { this.focused = true }
    write() {}
    paste(text: string) { this.pasted.push(text) }
    onData() { return { dispose() {} } }
    onBinary() { return { dispose() {} } }
    onResize() { return { dispose() {} } }
    dispose() { this.disposed = true }
  },
}))

vi.mock('@xterm/addon-webgl', () => ({
  WebglAddon: class {
    disposed = false
    lost?: () => void
    constructor() {
      if (xterm.webglFails) throw new Error('no WebGL')
      xterm.webgl.push(this)
    }
    onContextLoss(listener: () => void) { this.lost = listener; return { dispose() {} } }
    dispose() { this.disposed = true }
  },
}))

vi.mock('@xterm/addon-fit', () => ({
  FitAddon: class { fit() { xterm.fits++ } },
}))

class FakeSocket {
  static readonly OPEN = 1
  static instances: FakeSocket[] = []
  readyState = 0
  binaryType = 'blob'
  closed = false
  onopen: (() => void) | null = null
  onmessage: ((event: { data: unknown }) => void) | null = null
  onclose: ((event: { code: number; reason: string }) => void) | null = null
  constructor(public url: string) { FakeSocket.instances.push(this) }
  send() {}
  close() { this.closed = true }
}

describe('the terminal view', () => {
  beforeEach(() => {
    xterm.terminals.length = 0
    xterm.fits = 0
    xterm.webgl.length = 0
    xterm.webglFails = false
    xterm.fontLoads.length = 0
    Object.defineProperty(document, 'fonts', { configurable: true, value: { load: (font: string) => { xterm.fontLoads.push(font); return Promise.resolve([]) } } })
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('opens the chosen terminal full size and connects it to its socket', async () => {

    render(<View />)

    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    expect(FakeSocket.instances[0].url).toBe(`ws://${window.location.host}/api/terminals/6f1c/socket`)
    const terminal = xterm.terminals[0]
    expect(terminal.openedIn).toBe(screen.getByTestId('terminal'))
    await waitFor(() => expect(terminal.addons).toHaveLength(2)) // Fit, then WebGL once its code arrives.
    expect(terminal.focused).toBe(true)
    expect(xterm.fits).toBe(1)
    expect(screen.getByText('Connecting…')).toBeDefined()

    act(() => {
      FakeSocket.instances[0].readyState = FakeSocket.OPEN
      FakeSocket.instances[0].onopen?.()
    })
    expect(screen.getByText('Live')).toBeDefined()
  })

  test('uses the page monospace font', async () => {
    document.documentElement.style.setProperty('--font-jetbrains-mono', "'JetBrains Mono'")

    render(<View />)

    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    expect(xterm.terminals[0].options.fontFamily).toBe("'JetBrains Mono', monospace")
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('shows which agent it is, with the actions the page gives it', async () => {
    render(<TerminalView id="6f1c" title="Codex · Voxa" visible onEnded={() => {}} actions={<button type="button">End agent</button>} />)

    expect(screen.getByText('Codex · Voxa')).toBeDefined()
    expect(screen.getByRole('button', { name: 'End agent' })).toBeDefined()
  })

  test('when the terminal closes, the view says why', async () => {
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1011, reason: 'The terminal did not accept the input.' }))

    expect(screen.getByText('The terminal did not accept the input.')).toBeDefined()
  })

  test('when the agent ends, the view tells the page, which closes it', async () => {
    const ended = vi.fn()
    render(<View onEnded={ended} />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1000, reason: 'The terminal ended.' }))

    expect(ended).toHaveBeenCalledOnce()
  })

  test('a lost connection keeps the view, so it says why', async () => {
    const ended = vi.fn()
    render(<View onEnded={ended} />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1006, reason: '' }))

    expect(ended).not.toHaveBeenCalled()
    expect(screen.getByText('The connection to the terminal closed.')).toBeDefined()
  })

  test('a hidden terminal stays connected, and is fitted and focused when shown again', async () => {
    const { rerender } = render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    xterm.terminals[0].focused = false

    rerender(<View visible={false} />)
    expect(FakeSocket.instances[0].closed).toBe(false)
    rerender(<View visible />)

    expect(xterm.fits).toBe(2)
    expect(xterm.terminals[0].focused).toBe(true)
    expect(FakeSocket.instances).toHaveLength(1)
  })

  test('a hidden terminal is not fitted when the window resizes, only once it is shown', async () => {
    const { rerender } = render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    rerender(<View visible={false} />)

    act(() => { window.dispatchEvent(new Event('resize')) })
    expect(xterm.fits).toBe(1) // Only the first fit.

    rerender(<View visible />)
    expect(xterm.fits).toBe(2)
  })

  test('the terminal follows the size of the window', async () => {
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => { window.dispatchEvent(new Event('resize')) })

    expect(xterm.fits).toBe(2)
  })

  test('closing the view frees the terminal', async () => {
    const { unmount } = render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    unmount()
    window.dispatchEvent(new Event('resize'))

    expect(FakeSocket.instances[0].closed).toBe(true)
    expect(xterm.terminals[0].disposed).toBe(true)
    expect(xterm.fits).toBe(1)
  })
})

describe('the terminal view drawing', () => {
  beforeEach(() => {
    xterm.terminals.length = 0
    xterm.webgl.length = 0
    xterm.webglFails = false
    xterm.fontLoads.length = 0
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
    Object.defineProperty(document, 'fonts', { configurable: true, value: { load: (font: string) => { xterm.fontLoads.push(font); return Promise.resolve([]) } } })
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('waits for the monospace font, so characters are measured in it and line up', async () => {
    document.documentElement.style.setProperty('--font-jetbrains-mono', "'JetBrains Mono'")
    const pending: ((value: unknown) => void)[] = []
    Object.defineProperty(document, 'fonts', { configurable: true, value: { load: (font: string) => { xterm.fontLoads.push(font); return new Promise((resolve) => { pending.push(resolve) }) } } })

    render(<View />)
    await waitFor(() => expect(xterm.fontLoads).toEqual(["13px 'JetBrains Mono'", "bold 13px 'JetBrains Mono'"]))
    expect(xterm.terminals).toHaveLength(0)

    pending.forEach((loaded) => loaded([]))

    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('draws with WebGL, which draws table lines itself, and frees it with the terminal', async () => {
    const { unmount } = render(<View />)

    await waitFor(() => expect(xterm.webgl).toHaveLength(1))
    expect(xterm.terminals[0].addons).toContain(xterm.webgl[0])
    unmount()
    expect(xterm.terminals[0].disposed).toBe(true)
  })

  test('without WebGL, or when it is lost, the terminal keeps drawing the default way', async () => {
    xterm.webglFails = true
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    expect(xterm.terminals[0].addons).toHaveLength(1) // Only the fit addon.

    cleanup()
    xterm.webglFails = false
    render(<View />)
    await waitFor(() => expect(xterm.webgl).toHaveLength(1))
    xterm.webgl[0].lost?.()
    expect(xterm.webgl[0].disposed).toBe(true)
  })

  test.each([
    ['no font loading in the browser', undefined],
    ['a font the browser cannot load', { load: () => { throw new SyntaxError('bad font') } }],
  ])('with %s, the terminal still opens', async (_, fonts) => {
    document.documentElement.style.setProperty('--font-jetbrains-mono', "'JetBrains Mono'")
    Object.defineProperty(document, 'fonts', { configurable: true, value: fonts })

    render(<View />)

    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('a font that never finishes loading delays the terminal by one second at most', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      document.documentElement.style.setProperty('--font-jetbrains-mono', "'JetBrains Mono'")
      Object.defineProperty(document, 'fonts', { configurable: true, value: { load: () => new Promise(() => {}) } })
  
      render(<View />)
      await act(() => vi.advanceTimersByTimeAsync(900))
      expect(FakeSocket.instances).toHaveLength(0)
      await act(() => vi.advanceTimersByTimeAsync(200))

      await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    } finally {
      document.documentElement.style.removeProperty('--font-jetbrains-mono')
      vi.useRealTimers()
    }
  })

  test('a WebGL renderer that fails to start is freed, and the terminal draws the default way', async () => {
    xterm.webglActivationFails = true
    try {
  
      render(<View />)

      await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
      await waitFor(() => expect(xterm.webgl[0]?.disposed).toBe(true))
      expect(xterm.terminals[0].addons).toHaveLength(1) // Only the fit addon.
    } finally {
      xterm.webglActivationFails = false
    }
  })

  // Last in the file: these swap the WebGL module, which later tests would otherwise see.
  test('a WebGL chunk that never finishes loading does not keep the terminal closed', async () => {
    vi.resetModules()
    vi.doMock('@xterm/addon-webgl', () => new Promise(() => {}))
    try {
      const { default: Late } = await import('../app/_terminal/TerminalView')
  
      render(<Late id="6f1c" title="Codex · Voxa" visible onEnded={() => {}} />)

      await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
      expect(xterm.terminals[0].openedIn).toBe(screen.getByTestId('terminal'))
    } finally {
      vi.doUnmock('@xterm/addon-webgl')
      vi.resetModules()
    }
  })

  test('when the WebGL code cannot be loaded, the terminal opens with the default drawing', async () => {
    vi.resetModules()
    vi.doMock('@xterm/addon-webgl', () => { throw new Error('chunk failed') })
    try {
      const { default: Late } = await import('../app/_terminal/TerminalView')
  
      render(<Late id="6f1c" title="Codex · Voxa" visible onEnded={() => {}} />)

      await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
      expect(xterm.terminals[0].addons).toHaveLength(1) // Only the fit addon.
    } finally {
      vi.doUnmock('@xterm/addon-webgl')
      vi.resetModules()
    }
  })

  test('an image dragged over the terminal says it can be dropped, and dropped, its path is pasted into the agent', async () => {
    const sent: { url: string; init: RequestInit }[] = []
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      sent.push({ url, init })
      return new Response(JSON.stringify({ path: '/Users/simon/.switchboard/drops/a1.png' }), { status: 201 })
    })
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    goLive()
    const area = screen.getByTestId('terminal-drop-area')
    const photo = new File([new Uint8Array([0x89, 0x50])], 'IMG_0042.png', { type: 'image/png' })
    const transfer = { types: ['Files'], files: [photo], dropEffect: 'none' }

    fireEvent.dragOver(area, { dataTransfer: transfer })
    expect(screen.getByText('Drop to give the image to the agent')).toBeDefined()
    fireEvent.drop(area, { dataTransfer: transfer })

    await waitFor(() => expect(xterm.terminals[0].pasted).toEqual(['/Users/simon/.switchboard/drops/a1.png ']))
    expect(sent).toHaveLength(1)
    expect(sent[0].url).toBe('/api/drops')
    expect(sent[0].init.method).toBe('POST')
    expect(sent[0].init.body).toBe(photo)
    expect(screen.queryByText('Drop to give the image to the agent')).toBeNull()
    expect(xterm.terminals[0].focused).toBe(true)
  })

  test('dragging something that is not a file, such as text, is left to the browser', async () => {
    render(<View />)
    await waitFor(() => expect(xterm.terminals).toHaveLength(1))

    fireEvent.dragOver(screen.getByTestId('terminal-drop-area'), { dataTransfer: { types: ['text/plain'], files: [] } })

    expect(screen.queryByText('Drop to give the image to the agent')).toBeNull()
  })

  test('dragging away hides the hint', async () => {
    render(<View />)
    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    const area = screen.getByTestId('terminal-drop-area')

    fireEvent.dragOver(area, { dataTransfer: { types: ['Files'], files: [] } })
    fireEvent.dragLeave(area, { relatedTarget: null })

    expect(screen.queryByText('Drop to give the image to the agent')).toBeNull()
  })

  test('a refused drop says why in the header', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ error: 'Only PNG, JPEG, GIF and WebP images can be dropped on an agent.' }), { status: 415 }))
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    goLive()

    fireEvent.drop(screen.getByTestId('terminal-drop-area'), {
      dataTransfer: { types: ['Files'], files: [new File(['x'], 'a.heic', { type: 'image/heic' })] },
    })

    expect(await screen.findByText('Only PNG, JPEG, GIF and WebP images can be dropped on an agent.')).toBeDefined()
    expect(xterm.terminals[0].pasted).toEqual([])
  })

  // Codex review of #143, and Simon's first drop from Photos (2026-12-11): an image dropped while the terminal is not
  // connected was kept, but its path went nowhere and nothing said so.
  test.each([
    ['still connecting', () => {}],
    ['closed', () => act(() => FakeSocket.instances[0].onclose?.({ code: 1006, reason: '' }))],
  ])('an image dropped while the terminal is %s is not sent, and the header says why', async (_, after) => {
    const sent: unknown[] = []
    vi.stubGlobal('fetch', async (...call: unknown[]) => { sent.push(call); return new Response('{}', { status: 201 }) })
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    if (_ === 'closed') goLive()
    after()

    fireEvent.drop(screen.getByTestId('terminal-drop-area'), {
      dataTransfer: { types: ['Files'], files: [new File(['x'], 'a.png', { type: 'image/png' })] },
    })

    expect(await screen.findByText('The terminal is not connected, so the image was not given to the agent. Reload the page and drop it again.')).toBeDefined()
    expect(sent).toEqual([])
  })
})

function goLive() {
  act(() => {
    FakeSocket.instances[0].readyState = FakeSocket.OPEN
    FakeSocket.instances[0].onopen?.()
  })
}
