import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import TerminalPage from '../app/terminal/page'

const xterm = vi.hoisted(() => ({
  terminals: [] as { options: Record<string, unknown>; openedIn: HTMLElement | null; disposed: boolean; focused: boolean; addons: unknown[] }[],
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
    constructor(public options: Record<string, unknown>) { xterm.terminals.push(this) }
    loadAddon(addon: unknown) {
      if (xterm.webglActivationFails && xterm.webgl.includes(addon as never)) throw new Error('WebGL could not start')
      this.addons.push(addon)
    }
    open(element: HTMLElement) { this.openedIn = element }
    focus() { this.focused = true }
    write() {}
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

describe('the terminal page', () => {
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
    window.history.pushState(null, '', '/terminal.html?id=6f1c')

    render(<TerminalPage />)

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
    window.history.pushState(null, '', '/terminal.html?id=6f1c')

    render(<TerminalPage />)

    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    expect(xterm.terminals[0].options.fontFamily).toBe("'JetBrains Mono', monospace")
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('when the terminal closes, the page says why', async () => {
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1011, reason: 'The terminal did not accept the input.' }))

    expect(screen.getByText('The terminal did not accept the input.')).toBeDefined()
  })

  test('when the agent ends, its tab closes, or goes back to the overview if the browser keeps it', async () => {
    const close = vi.fn()
    const assign = vi.fn()
    vi.stubGlobal('close', close)
    vi.stubGlobal('location', { ...window.location, assign })
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1000, reason: 'The terminal ended.' }))

    expect(close).toHaveBeenCalledOnce()
    expect(assign).toHaveBeenCalledWith('/')
  })

  test('a lost connection keeps the page, so it says why', async () => {
    const close = vi.fn()
    vi.stubGlobal('close', close)
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => FakeSocket.instances[0].onclose?.({ code: 1006, reason: '' }))

    expect(close).not.toHaveBeenCalled()
    expect(screen.getByText('The connection to the terminal closed.')).toBeDefined()
  })

  test('the terminal follows the size of the window', async () => {
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    act(() => { window.dispatchEvent(new Event('resize')) })

    expect(xterm.fits).toBe(2)
  })

  test('leaving the page closes the view and frees the terminal', async () => {
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    const { unmount } = render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))

    unmount()
    window.dispatchEvent(new Event('resize'))

    expect(FakeSocket.instances[0].closed).toBe(true)
    expect(xterm.terminals[0].disposed).toBe(true)
    expect(xterm.fits).toBe(1)
  })

  test('without a chosen terminal the page says where to choose one, and connects nothing', async () => {
    window.history.pushState(null, '', '/terminal.html')

    render(<TerminalPage />)

    await waitFor(() => expect(screen.getByText('No terminal chosen. Open one from the overview.')).toBeDefined())
    expect(FakeSocket.instances).toHaveLength(0)
    expect(screen.getByRole('link', { name: 'Switchboard' }).getAttribute('href')).toBe('/')
  })
})

describe('the terminal page drawing', () => {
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
    window.history.pushState(null, '', '/terminal.html?id=6f1c')

    render(<TerminalPage />)
    await waitFor(() => expect(xterm.fontLoads).toEqual(["13px 'JetBrains Mono'", "bold 13px 'JetBrains Mono'"]))
    expect(xterm.terminals).toHaveLength(0)

    pending.forEach((loaded) => loaded([]))

    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('draws with WebGL, which draws table lines itself, and frees it with the terminal', async () => {
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    const { unmount } = render(<TerminalPage />)

    await waitFor(() => expect(xterm.webgl).toHaveLength(1))
    expect(xterm.terminals[0].addons).toContain(xterm.webgl[0])
    unmount()
    expect(xterm.terminals[0].disposed).toBe(true)
  })

  test('without WebGL, or when it is lost, the terminal keeps drawing the default way', async () => {
    xterm.webglFails = true
    window.history.pushState(null, '', '/terminal.html?id=6f1c')
    render(<TerminalPage />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    expect(xterm.terminals[0].addons).toHaveLength(1) // Only the fit addon.

    cleanup()
    xterm.webglFails = false
    render(<TerminalPage />)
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
    window.history.pushState(null, '', '/terminal.html?id=6f1c')

    render(<TerminalPage />)

    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    document.documentElement.style.removeProperty('--font-jetbrains-mono')
  })

  test('a font that never finishes loading delays the terminal by one second at most', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      document.documentElement.style.setProperty('--font-jetbrains-mono', "'JetBrains Mono'")
      Object.defineProperty(document, 'fonts', { configurable: true, value: { load: () => new Promise(() => {}) } })
      window.history.pushState(null, '', '/terminal.html?id=6f1c')

      render(<TerminalPage />)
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
      window.history.pushState(null, '', '/terminal.html?id=6f1c')

      render(<TerminalPage />)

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
      const { default: Page } = await import('../app/terminal/page')
      window.history.pushState(null, '', '/terminal.html?id=6f1c')

      render(<Page />)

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
      const { default: Page } = await import('../app/terminal/page')
      window.history.pushState(null, '', '/terminal.html?id=6f1c')

      render(<Page />)

      await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
      expect(xterm.terminals[0].addons).toHaveLength(1) // Only the fit addon.
    } finally {
      vi.doUnmock('@xterm/addon-webgl')
      vi.resetModules()
    }
  })
})
