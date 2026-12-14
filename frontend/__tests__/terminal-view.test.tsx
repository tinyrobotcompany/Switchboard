import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import TerminalView from '../app/_terminal/TerminalView'
import { DefaultAppearance, Themes, forgetAppearance } from '../app/_terminal/appearance'
import { forgetEditor } from '../app/_terminal/fileLinks'

/** The terminal as the page shows it: chosen in the sidebar, so it is visible. */
function View({ visible = true, onEnded = () => {}, directory }: { visible?: boolean; onEnded?: () => void; directory?: string }) {
  return <TerminalView id="6f1c" title="Codex · Voxa" directory={directory} visible={visible} onEnded={onEnded} />
}

const xterm = vi.hoisted(() => ({
  terminals: [] as { options: Record<string, unknown>; openedIn: HTMLElement | null; disposed: boolean; focused: boolean; addons: unknown[]; pasted: string[]; keys?: (event: KeyboardEvent) => boolean; unicode: { activeVersion: string } }[],
  fits: 0,
  webgl: [] as { disposed: boolean; lost?: () => void }[],
  webglFails: false,
  webglActivationFails: false,
  fontLoads: [] as string[],
  links: [] as { handler: (event: MouseEvent, uri: string) => void }[],
  searches: [] as { calls: [string, string, Record<string, unknown>?][]; cleared: number; results?: (event: { resultIndex: number; resultCount: number }) => void; found: boolean }[],
}))

vi.mock('@xterm/addon-web-links', () => ({
  WebLinksAddon: class { constructor(public handler: (event: MouseEvent, uri: string) => void) { xterm.links.push(this) } },
}))

vi.mock('@xterm/addon-unicode11', () => ({ Unicode11Addon: class {} }))

vi.mock('@xterm/addon-search', () => ({
  SearchAddon: class {
    calls: [string, string, Record<string, unknown>?][] = []
    cleared = 0
    found = true
    results?: (event: { resultIndex: number; resultCount: number }) => void
    constructor() { xterm.searches.push(this) }
    findNext(term: string, options?: Record<string, unknown>) { this.calls.push(['next', term, options]); return this.found }
    findPrevious(term: string, options?: Record<string, unknown>) { this.calls.push(['previous', term, options]); return this.found }
    clearDecorations() { this.cleared++ }
    onDidChangeResults(listener: (event: { resultIndex: number; resultCount: number }) => void) { this.results = listener; return { dispose() {} } }
  },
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
    keys?: (event: KeyboardEvent) => boolean
    unicode = { activeVersion: '6' }
    lines: string[] = []
    linkProviders: { provideLinks(y: number, callback: (links: { text: string; range: unknown; activate(event: MouseEvent, text: string): void }[] | undefined) => void): void }[] = []
    buffer = { active: { getLine: (y: number) => (y in this.lines ? { translateToString: () => this.lines[y] } : undefined) } }
    registerLinkProvider(provider: never) { this.linkProviders.push(provider); return { dispose() {} } }
    attachCustomKeyEventHandler(handler: (event: KeyboardEvent) => boolean) { this.keys = handler }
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
    await waitFor(() => expect(terminal.addons).toHaveLength(5)) // Fit, Unicode 11, links, search, then WebGL once its code arrives.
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

  test('the terminal follows the size of its own space too, as when a second terminal opens beside it', async () => {
    const observers: { changed: () => void; watched: Element[]; stopped: boolean }[] = []
    vi.stubGlobal('ResizeObserver', class {
      watched: Element[] = []
      stopped = false
      constructor(public changed: () => void) { observers.push(this) }
      observe(element: Element) { this.watched.push(element) }
      disconnect() { this.stopped = true }
    })
    const { unmount } = render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    expect(observers[0].watched).toEqual([screen.getByTestId('terminal')])

    act(() => observers[0].changed())
    expect(xterm.fits).toBe(2)

    unmount()
    expect(observers[0].stopped).toBe(true)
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
    expect(xterm.terminals[0].addons).toHaveLength(4) // Fit, Unicode 11, links and search: no WebGL.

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
      expect(xterm.terminals[0].addons).toHaveLength(4) // Fit, Unicode 11, links and search: no WebGL.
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
      expect(xterm.terminals[0].addons).toHaveLength(4) // Fit, Unicode 11, links and search: no WebGL.
    } finally {
      vi.doUnmock('@xterm/addon-webgl')
      vi.resetModules()
    }
  })

  // Simon's drop of a .md file on 2026-12-14 was refused (issue #162): any file is given to the agent now.
  test('a file dragged over the terminal says it can be dropped, and dropped, its path is pasted into the agent', async () => {
    const sent: { url: string; init: RequestInit }[] = []
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      sent.push({ url, init })
      return new Response(JSON.stringify({ path: '/Users/simon/.switchboard/drops/a1/PRD.md' }), { status: 201 })
    })
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    goLive()
    const area = screen.getByTestId('terminal-drop-area')
    const photo = new File(['# Plan'], 'PRD.md', { type: 'text/markdown' })
    const transfer = { types: ['Files'], files: [photo], dropEffect: 'none' }

    fireEvent.dragOver(area, { dataTransfer: transfer })
    expect(screen.getByText('Drop to give the file to the agent')).toBeDefined()
    fireEvent.drop(area, { dataTransfer: transfer })

    await waitFor(() => expect(xterm.terminals[0].pasted).toEqual(['/Users/simon/.switchboard/drops/a1/PRD.md ']))
    expect(sent).toHaveLength(1)
    expect(sent[0].url).toBe('/api/drops?name=PRD.md')
    expect(sent[0].init.method).toBe('POST')
    expect(sent[0].init.body).toBe(photo)
    expect(screen.queryByText('Drop to give the file to the agent')).toBeNull()
    expect(xterm.terminals[0].focused).toBe(true)
  })

  test('dragging something that is not a file, such as text, is left to the browser', async () => {
    render(<View />)
    await waitFor(() => expect(xterm.terminals).toHaveLength(1))

    fireEvent.dragOver(screen.getByTestId('terminal-drop-area'), { dataTransfer: { types: ['text/plain'], files: [] } })

    expect(screen.queryByText('Drop to give the file to the agent')).toBeNull()
  })

  test('dragging away hides the hint', async () => {
    render(<View />)
    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    const area = screen.getByTestId('terminal-drop-area')

    fireEvent.dragOver(area, { dataTransfer: { types: ['Files'], files: [] } })
    fireEvent.dragLeave(area, { relatedTarget: null })

    expect(screen.queryByText('Drop to give the file to the agent')).toBeNull()
  })

  test('a refused drop says why in the header', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ error: 'Files over 20 MB cannot be dropped on an agent.' }), { status: 413 }))
    render(<View />)
    await waitFor(() => expect(FakeSocket.instances).toHaveLength(1))
    goLive()

    fireEvent.drop(screen.getByTestId('terminal-drop-area'), {
      dataTransfer: { types: ['Files'], files: [new File(['x'], 'big.bin')] },
    })

    expect(await screen.findByText('Files over 20 MB cannot be dropped on an agent.')).toBeDefined()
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

    expect(await screen.findByText('The terminal is not connected, so the file was not given to the agent. Reload the page and drop it again.')).toBeDefined()
    expect(sent).toEqual([])
  })
})

function goLive() {
  act(() => {
    FakeSocket.instances[0].readyState = FakeSocket.OPEN
    FakeSocket.instances[0].onopen?.()
  })
}

describe('the terminal appearance (Simon, 2026-12-12)', () => {
  const theme = (id: string) => Themes.find((known) => known.id === id)!.colors
  const saved = () => JSON.parse(localStorage.getItem('switchboard.appearance') ?? '{}')
  const platform = (name: string) => Object.defineProperty(navigator, 'platform', { configurable: true, value: name })

  beforeEach(() => {
    xterm.terminals.length = 0
    xterm.fits = 0
    xterm.fontLoads.length = 0
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
    Object.defineProperty(document, 'fonts', { configurable: true, value: { load: (font: string) => { xterm.fontLoads.push(font); return Promise.resolve([]) } } })
    localStorage.clear()
    forgetAppearance()
    platform('MacIntel')
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('opens with the saved theme, text size and cursor, framed in the theme background', async () => {
    localStorage.setItem('switchboard.appearance', JSON.stringify({ ...DefaultAppearance, theme: 'neon', fontSize: 18, cursor: 'bar' }))

    render(<View />)

    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    expect(xterm.terminals[0].options).toMatchObject({ theme: theme('neon'), fontSize: 18, cursorStyle: 'bar', minimumContrastRatio: 4.5 })
    expect(screen.getByTestId('terminal-drop-area').style.backgroundColor).toBe('rgb(18, 11, 31)')
  })

  test('the Appearance panel changes the theme, text size, font and cursor of the open terminal', async () => {
    document.documentElement.style.setProperty('--font-fira-code', "'Fira Code'")
    render(<View />)
    await waitFor(() => expect(xterm.terminals).toHaveLength(1))
    const terminal = xterm.terminals[0]
    const button = screen.getByRole('button', { name: 'Appearance' })
    expect(button.getAttribute('aria-expanded')).toBe('false')

    fireEvent.click(button)
    const panel = screen.getByRole('dialog', { name: 'Terminal appearance' })
    expect(button.getAttribute('aria-expanded')).toBe('true')
    expect((screen.getByRole('radio', { name: 'Midnight' }) as HTMLInputElement).checked).toBe(true)

    fireEvent.click(screen.getByRole('radio', { name: 'Ember' }))
    await waitFor(() => expect(terminal.options.theme).toEqual(theme('ember')))

    const fits = xterm.fits
    fireEvent.click(screen.getByRole('button', { name: 'Larger text' }))
    await waitFor(() => expect(terminal.options.fontSize).toBe(14))
    expect(xterm.fits).toBeGreaterThan(fits) // A new size changes how many lines and columns fit.
    expect(panel.textContent).toContain('14 px')
    fireEvent.click(screen.getByRole('button', { name: 'Smaller text' }))
    fireEvent.click(screen.getByRole('button', { name: 'Smaller text' }))
    await waitFor(() => expect(terminal.options.fontSize).toBe(12))
    fireEvent.click(screen.getByRole('button', { name: 'Default size' }))
    await waitFor(() => expect(terminal.options.fontSize).toBe(13))

    fireEvent.change(screen.getByRole('combobox', { name: 'Font' }), { target: { value: 'fira-code' } })
    await waitFor(() => expect(terminal.options.fontFamily).toBe("'Fira Code', monospace"))
    expect(xterm.fontLoads).toContain("bold 13px 'Fira Code'") // Loaded first, so characters are measured in it.

    fireEvent.click(screen.getByRole('radio', { name: 'Underline' }))
    await waitFor(() => expect(terminal.options.cursorStyle).toBe('underline'))
    // This terminal's own appearance; the default for the others is untouched.
    expect(JSON.parse(localStorage.getItem('switchboard.appearance.terminals') ?? '{}'))
      .toEqual({ '6f1c': { theme: 'ember', fontSize: 13, font: 'fira-code', cursor: 'underline' } })
    expect(saved()).toEqual({})
    document.documentElement.style.removeProperty('--font-fira-code')
  })

  test('a change in one terminal leaves the other alone; Use for all terminals gives every terminal its look (Simon, 2026-12-12)', async () => {
    render(<><TerminalView id="one" title="Codex · Voxa" visible onEnded={() => {}} /><TerminalView id="two" title="Claude Code · Tempo" visible onEnded={() => {}} /></>)
    await waitFor(() => expect(xterm.terminals).toHaveLength(2))
    const [one, two] = xterm.terminals
    const [first, second] = screen.getAllByRole('button', { name: 'Appearance' })

    fireEvent.click(first)
    expect(screen.getByRole('dialog', { name: 'Terminal appearance' }).textContent).toContain('Uses the default appearance.')
    expect((screen.getByRole('button', { name: 'Use for all terminals' }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('radio', { name: 'Neon' }))
    await waitFor(() => expect(one.options.theme).toEqual(theme('neon')))
    expect(two.options.theme).toEqual(theme('midnight'))
    expect(screen.getByRole('dialog', { name: 'Terminal appearance' }).textContent).toContain('This terminal has its own appearance.')

    fireEvent.click(screen.getByRole('button', { name: 'Use for all terminals' }))
    await waitFor(() => expect(two.options.theme).toEqual(theme('neon')))
    expect(saved().theme).toBe('neon')

    fireEvent.click(first) // Close the first panel.
    fireEvent.click(second)
    fireEvent.click(screen.getByRole('radio', { name: 'Ember' }))
    await waitFor(() => expect(two.options.theme).toEqual(theme('ember')))
    fireEvent.click(screen.getByRole('button', { name: 'Use the default' }))
    await waitFor(() => expect(two.options.theme).toEqual(theme('neon')))
    expect(one.options.theme).toEqual(theme('neon'))
  })

  test('opened, the panel takes the focus, so Escape, pressed at once, closes it and gives the focus back (Codex review of #148)', async () => {
    render(<View />)
    const button = screen.getByRole('button', { name: 'Appearance' })
    button.focus()
    fireEvent.click(button)

    // The focus moves into the panel, on the chosen theme, so the keys reach it.
    const dialog = screen.getByRole('dialog', { name: 'Terminal appearance' })
    expect(dialog.contains(document.activeElement)).toBe(true)
    expect(document.activeElement).toBe(screen.getByRole('radio', { name: 'Midnight' }))
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(button)
  })

  test('Escape closes the panel even when the focus has gone elsewhere, such as back to its button', async () => {
    render(<View />)
    const button = screen.getByRole('button', { name: 'Appearance' })
    fireEvent.click(button)
    button.focus()

    fireEvent.keyDown(button, { key: 'Escape' })

    expect(screen.queryByRole('dialog')).toBeNull()
  })

  test('a click outside the panel closes it', async () => {
    render(<View />)
    fireEvent.click(screen.getByRole('button', { name: 'Appearance' }))

    fireEvent.pointerDown(screen.getByTestId('terminal'))

    expect(screen.queryByRole('dialog')).toBeNull()
  })

  const key = (init: KeyboardEventInit) => {
    const event = new KeyboardEvent('keydown', { cancelable: true, ...init })
    return { event, passed: xterm.terminals[0].keys!(event) }
  }

  test('in the terminal, Cmd+plus, Cmd+minus and Cmd+0 change the text size on a Mac, not the page zoom', async () => {
    render(<View />)
    await waitFor(() => expect(xterm.terminals[0]?.keys).toBeDefined())

    const bigger = key({ key: '=', metaKey: true })
    expect([bigger.passed, bigger.event.defaultPrevented]).toEqual([false, true])
    await waitFor(() => expect(xterm.terminals[0].options.fontSize).toBe(14))
    act(() => { key({ key: '-', metaKey: true }) })
    act(() => { key({ key: '-', metaKey: true }) })
    await waitFor(() => expect(xterm.terminals[0].options.fontSize).toBe(12))
    act(() => { key({ key: '0', metaKey: true }) })
    await waitFor(() => expect(xterm.terminals[0].options.fontSize).toBe(13))

    // Every other key, and Ctrl on a Mac (Ctrl+minus is an undo in the shell), still reaches the agent.
    expect(key({ key: '=' }).passed).toBe(true)
    expect(key({ key: '-', ctrlKey: true }).passed).toBe(true)
    expect(key({ key: 'c', metaKey: true }).passed).toBe(true)
  })

  test('on Linux, it is Ctrl+plus and Ctrl+minus, as in its own terminals', async () => {
    platform('Linux x86_64')
    render(<View />)
    await waitFor(() => expect(xterm.terminals[0]?.keys).toBeDefined())

    act(() => { key({ key: '+', ctrlKey: true, shiftKey: true }) })

    await waitFor(() => expect(xterm.terminals[0].options.fontSize).toBe(14))
    expect(key({ key: '=', metaKey: true }).passed).toBe(true)
  })
})

describe('which agent a terminal is, and when it needs Simon (Simon, 2026-12-12)', () => {
  beforeEach(() => {
    xterm.terminals.length = 0
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
    localStorage.clear()
    forgetAppearance()
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test("the header carries the agent's colour: Claude Code warm, Codex cool", () => {
    const { rerender } = render(<TerminalView id="6f1c" title="Claude Code · Voxa" agent="claudeCode" visible onEnded={() => {}} />)
    expect(screen.getByTestId('terminal-header').dataset.agent).toBe('claudeCode')
    expect(screen.getByTestId('terminal-header').className).toContain('border-t-claude')

    rerender(<TerminalView id="6f1c" title="Codex · Voxa" agent="codex" visible onEnded={() => {}} />)
    expect(screen.getByTestId('terminal-header').className).toContain('border-t-codex')
  })

  test('an agent that needs Simon says so in words, and its terminal frame pulses unless motion is reduced', () => {
    const { rerender } = render(<TerminalView id="6f1c" title="Claude Code · Voxa" agent="claudeCode" visible onEnded={() => {}} />)
    expect(screen.queryByText('Needs you')).toBeNull()

    rerender(<TerminalView id="6f1c" title="Claude Code · Voxa" agent="claudeCode" needsYou visible onEnded={() => {}} />)

    expect(screen.getByText('Needs you')).toBeDefined()
    const frame = screen.getByTestId('terminal-drop-area')
    expect(frame.dataset.needsYou).toBe('true')
    // The frame is an outline, so the pulse (a shadow drawn inwards, never clipped) cannot wipe it out.
    expect(frame.className).toContain('outline-attn')
    expect(frame.className).toContain('motion-safe:animate-frame-attention')
  })
})

describe('links, search and emoji in the terminal (Simon, 2026-12-12)', () => {
  const platform = (name: string) => Object.defineProperty(navigator, 'platform', { configurable: true, value: name })
  beforeEach(() => {
    xterm.terminals.length = 0
    xterm.links.length = 0
    xterm.searches.length = 0
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
    localStorage.clear()
    forgetAppearance()
    platform('MacIntel')
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const opened = async () => {
    render(<View />)
    await waitFor(() => expect(xterm.searches).toHaveLength(1))
    return { terminal: xterm.terminals[0], search: xterm.searches[0] }
  }
  const press = (init: KeyboardEventInit) => {
    const event = new KeyboardEvent('keydown', { cancelable: true, ...init })
    let passed = true
    act(() => { passed = xterm.terminals[0].keys!(event) })
    return { passed, prevented: event.defaultPrevented }
  }

  test('a clicked web address opens in a new tab that cannot reach back to Switchboard', async () => {
    await opened()
    const open = vi.spyOn(window, 'open').mockImplementation(() => null)

    xterm.links[0].handler(new MouseEvent('click'), 'https://github.com/tinyrobotcompany/Switchboard/pull/149')

    expect(open).toHaveBeenCalledWith('https://github.com/tinyrobotcompany/Switchboard/pull/149', '_blank', 'noopener,noreferrer')
    open.mockRestore()
  })

  test('only http and https addresses open: anything an agent prints that runs code or reads files does not', async () => {
    await opened()
    const open = vi.spyOn(window, 'open').mockImplementation(() => null)

    for (const uri of ['javascript:alert(1)', 'file:///etc/passwd', 'data:text/html,hi', 'vscode://file/x', 'not an address']) {
      xterm.links[0].handler(new MouseEvent('click'), uri)
    }

    expect(open).not.toHaveBeenCalled()
    open.mockRestore()
  })

  test("links an agent prints as terminal hyperlinks, as Claude Code does, open the same safe way, with no browser dialog", async () => {
    const { terminal } = await opened()
    const open = vi.spyOn(window, 'open').mockImplementation(() => null)
    const handler = terminal.options.linkHandler as { activate: (event: MouseEvent, uri: string) => void; allowNonHttpProtocols?: boolean }

    handler.activate(new MouseEvent('click'), 'https://example.com/switchboard-link-test')
    handler.activate(new MouseEvent('click'), 'javascript:alert(1)')

    expect(open.mock.calls).toEqual([['https://example.com/switchboard-link-test', '_blank', 'noopener,noreferrer']])
    expect(handler.allowNonHttpProtocols).toBe(false)
    open.mockRestore()
  })

  test('emoji and other wide characters take the width Unicode 11 gives them, so lines stay aligned', async () => {
    const { terminal } = await opened()
    expect(terminal.options.allowProposedApi).toBe(true)
    expect(terminal.unicode.activeVersion).toBe('11')
  })

  test('Cmd+F opens a find bar that searches as Simon types and counts the matches', async () => {
    const { search } = await opened()

    expect(press({ key: 'f', metaKey: true })).toEqual({ passed: false, prevented: true })
    const field = screen.getByRole('searchbox', { name: 'Find in terminal' })
    expect(document.activeElement).toBe(field)

    fireEvent.change(field, { target: { value: 'error' } })
    expect(search.calls.at(-1)?.slice(0, 2)).toEqual(['next', 'error'])
    expect(search.calls.at(-1)?.[2]).toMatchObject({ incremental: true })
    expect(search.calls.at(-1)?.[2]?.decorations).toBeDefined() // Every match is highlighted.
    act(() => search.results?.({ resultIndex: 1, resultCount: 5 }))
    expect(screen.getByText('2 of 5')).toBeDefined()

    fireEvent.keyDown(field, { key: 'Enter' })
    expect(search.calls.at(-1)?.slice(0, 2)).toEqual(['next', 'error'])
    fireEvent.keyDown(field, { key: 'Enter', shiftKey: true })
    expect(search.calls.at(-1)?.slice(0, 2)).toEqual(['previous', 'error'])
    fireEvent.click(screen.getByRole('button', { name: 'Previous match' }))
    fireEvent.click(screen.getByRole('button', { name: 'Next match' }))
    expect(search.calls.slice(-2).map((call) => call[0])).toEqual(['previous', 'next'])
  })

  test('emptying the find field clears the highlights and the count (Codex review of #150)', async () => {
    const { search } = await opened()
    press({ key: 'f', metaKey: true })
    const field = screen.getByRole('searchbox', { name: 'Find in terminal' })
    fireEvent.change(field, { target: { value: 'error' } })
    act(() => search.results?.({ resultIndex: 0, resultCount: 3 }))

    fireEvent.change(field, { target: { value: '' } })

    expect(search.cleared).toBe(1)
    expect(screen.queryByText('1 of 3')).toBeNull()
    act(() => search.results?.({ resultIndex: 0, resultCount: 3 })) // A late result of the old search shows nothing.
    expect(screen.queryByText('1 of 3')).toBeNull()
  })

  test('says when nothing matches', async () => {
    const { search } = await opened()
    search.found = false
    press({ key: 'f', metaKey: true })

    fireEvent.change(screen.getByRole('searchbox', { name: 'Find in terminal' }), { target: { value: 'nowhere' } })
    act(() => search.results?.({ resultIndex: -1, resultCount: 0 }))

    expect(screen.getByText('No match')).toBeDefined()
  })

  test('Escape closes the find bar, clears the highlights and gives the keys back to the terminal', async () => {
    const { terminal, search } = await opened()
    press({ key: 'f', metaKey: true })
    terminal.focused = false

    fireEvent.keyDown(screen.getByRole('searchbox', { name: 'Find in terminal' }), { key: 'Escape' })

    expect(screen.queryByRole('searchbox')).toBeNull()
    expect(search.cleared).toBeGreaterThan(0)
    expect(terminal.focused).toBe(true)
  })

  test('on Linux it is Ctrl+Shift+F, as in its terminals; Ctrl+F stays the shell key that moves forward', async () => {
    platform('Linux x86_64')
    await opened()

    expect(press({ key: 'f', ctrlKey: true }).passed).toBe(true)
    expect(screen.queryByRole('searchbox')).toBeNull()
    expect(press({ key: 'F', ctrlKey: true, shiftKey: true }).passed).toBe(false)
    expect(screen.getByRole('searchbox', { name: 'Find in terminal' })).toBeDefined()
  })
})

describe('file paths open in the chosen editor (issue #156; Simon, 2026-12-13)', () => {
  type Link = { text: string; range: unknown; activate(event: MouseEvent, text: string): void }
  beforeEach(() => {
    xterm.terminals.length = 0
    xterm.searches.length = 0
    FakeSocket.instances = []
    vi.stubGlobal('WebSocket', FakeSocket)
    localStorage.clear()
    forgetAppearance()
    forgetEditor()
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const opened = async () => {
    render(<View directory="/Users/example/demo" />)
    await waitFor(() => expect(xterm.searches).toHaveLength(1))
    return xterm.terminals[0] as unknown as { lines: string[]; linkProviders: { provideLinks(y: number, callback: (links: Link[] | undefined) => void): void }[] }
  }
  const linksOn = (terminal: Awaited<ReturnType<typeof opened>>, text: string) => {
    terminal.lines[0] = text
    let links: Link[] | undefined
    terminal.linkProviders[0].provideLinks(1, (found) => { links = found })
    return links
  }

  test("a path relative to the agent's folder is a link that opens the file at its line", async () => {
    localStorage.setItem('switchboard.editor', '"vscode"')
    const terminal = await opened()
    const open = vi.spyOn(window, 'open').mockImplementation(() => null)

    const [link] = linksOn(terminal, '⏺ Update(src/a.ts:3)')!
    expect(link.text).toBe('src/a.ts:3')
    expect(link.range).toEqual({ start: { x: 10, y: 1 }, end: { x: 19, y: 1 } }) // Cells, counted from 1, end included.
    link.activate(new MouseEvent('click'), link.text)

    expect(open).toHaveBeenCalledWith('vscode://file/Users/example/demo/src/a.ts:3', '_self')
    open.mockRestore()
  })

  test("with Don't open, which is the default, no path is a link", async () => {
    const terminal = await opened()
    expect(linksOn(terminal, 'Edited src/a.ts and /Users/example/b.md')).toBeUndefined()
  })

  test('an editor chosen while the terminal is open applies at once', async () => {
    const terminal = await opened()
    fireEvent.click(screen.getByRole('button', { name: 'Appearance' }))
    fireEvent.change(screen.getByRole('combobox', { name: 'Open file paths in' }), { target: { value: 'zed' } })

    expect(localStorage.getItem('switchboard.editor')).toBe('"zed"')
    expect(linksOn(terminal, 'see /Users/example/b.md')?.map((link) => link.text)).toEqual(['/Users/example/b.md'])
  })

  test('a line with no path, or past the end of the screen, has no links', async () => {
    localStorage.setItem('switchboard.editor', '"cursor"')
    const terminal = await opened()
    expect(linksOn(terminal, 'All 412 tests pass in 3.5 s')).toBeUndefined()
    let links: Link[] | undefined = []
    terminal.linkProviders[0].provideLinks(5, (found) => { links = found })
    expect(links).toBeUndefined()
  })
})
