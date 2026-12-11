'use client'

import '@xterm/xterm/css/xterm.css'
import { useEffect, useRef, useState, type DragEvent, type ReactNode } from 'react'
import { dropImages, sendImage } from './drop'
import { openTerminal, type TerminalStatus } from './socket'

/**
 * One agent terminal, live and typeable (PRD CTL-02), shown beside the sidebar. A hidden terminal stays connected, so
 * Simon can move between agents without losing any; `onEnded` tells the page when the agent has ended.
 */
export default function TerminalView({ id, title, visible, onEnded, actions }: {
  id: string
  title: string
  visible: boolean
  onEnded: () => void
  /** What the page offers for this agent, shown in the terminal's header (for example, ending it). */
  actions?: ReactNode
}) {
  const container = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<TerminalStatus>('connecting')
  const shown = useRef<() => void>(() => {})
  const paste = useRef<(text: string) => void>(() => {})
  const [dragging, setDragging] = useState(false)
  const [dropProblem, setDropProblem] = useState<string | null>(null)
  const isVisible = useRef(visible)
  const ended = useRef(onEnded)
  useEffect(() => {
    ended.current = onEnded
  }, [onEnded])

  useEffect(() => {
    // A hidden terminal has no size, so it is fitted to its space again, and takes the keys, when it is shown.
    isVisible.current = visible
    if (visible) shown.current()
  }, [visible])

  useEffect(() => {
    let stopped = false
    let stop = () => {}
    const font = getComputedStyle(document.documentElement).getPropertyValue('--font-jetbrains-mono').trim()
    // xterm.js measures one character once, so the font must be loaded first, or every line is laid out with the
    // fallback font's widths and drifts. xterm.js needs the browser, so it loads only here, never in the pre-render.
    Promise.all([import('@xterm/xterm'), import('@xterm/addon-fit'), fontLoaded(font)]).then(([{ Terminal }, { FitAddon }]) => {
      if (stopped || !container.current) return

      const terminal = new Terminal({
        fontFamily: font ? `${font}, monospace` : 'monospace',
        fontSize: 13,
        cursorBlink: true,
        theme: { background: '#0e1014' },
      })
      const fit = new FitAddon()
      terminal.loadAddon(fit)
      terminal.open(container.current)
      fit.fit()
      const close = openTerminal(WebSocket, window.location, id, terminal, (next) => {
        setStatus(next)
        // The agent ended and its terminal closed (issue #24), so the page has nothing left to show for it.
        if (typeof next === 'object' && next.ended) ended.current()
      })
      const refit = () => {
        if (isVisible.current) fit.fit() // A hidden terminal is fitted when it is shown again.
      }
      window.addEventListener('resize', refit)
      terminal.focus()
      shown.current = () => {
        fit.fit()
        terminal.focus()
      }
      paste.current = (text) => {
        terminal.paste(text) // As a paste, so the agent reads the paths as dropped files, as in a native terminal.
        terminal.focus()
      }
      stop = () => {
        paste.current = () => {}
        window.removeEventListener('resize', refit)
        close()
        terminal.dispose()
      }
      // WebGL draws box and table lines itself, so they join up whatever the font. It is optional, so the terminal
      // opens with the default renderer and switches when, and if, the WebGL code arrives.
      import('@xterm/addon-webgl').then(({ WebglAddon }) => {
        if (stopped) return
        let webgl: { dispose(): void } | undefined
        try {
          const addon = new WebglAddon()
          webgl = addon
          addon.onContextLoss(() => addon.dispose())
          terminal.loadAddon(addon)
        } catch {
          webgl?.dispose() // No WebGL in this browser: free what was made and keep the default renderer.
        }
      }, () => {}) // Its code could not load: the default renderer keeps drawing.
    })

    return () => {
      stopped = true
      stop()
    }
  }, [id])

  // Only files are taken: dragged text or links are left to the browser.
  const carriesFiles = (event: DragEvent) => Array.from(event.dataTransfer?.types ?? []).includes('Files')
  const dragOver = (event: DragEvent) => {
    if (!carriesFiles(event)) return
    event.preventDefault()
    event.dataTransfer.dropEffect = 'copy'
    setDragging(true)
  }
  const dragLeave = (event: DragEvent) => {
    if (!(event.relatedTarget instanceof Node && event.currentTarget.contains(event.relatedTarget))) setDragging(false)
  }
  const drop = (event: DragEvent) => {
    if (!carriesFiles(event)) return
    event.preventDefault()
    setDragging(false)
    if (status !== 'live') {
      // Its path would go nowhere: say so rather than keep an image the agent never gets (Codex review of #143).
      setDropProblem('The terminal is not connected, so the image was not given to the agent. Reload the page and drop it again.')
      return
    }
    setDropProblem(null)
    void dropImages(Array.from(event.dataTransfer.files), sendImage, (text) => paste.current(text)).then(setDropProblem)
  }

  return (
    <div className="flex h-full flex-col">
      <div className="flex items-center gap-4 border-b border-line bg-surface px-5 py-2">
        <span className="font-semibold">{title}</span>
        <div className="flex-auto" />
        {dropProblem && <span role="alert" className="text-[13px] text-attn">{dropProblem}</span>}
        <StatusText status={status} />
        {actions}
      </div>
      <div
        data-testid="terminal-drop-area"
        className="relative min-h-0 flex-1 bg-bg p-2"
        onDragOver={dragOver}
        onDragLeave={dragLeave}
        onDrop={drop}
      >
        <div ref={container} data-testid="terminal" className="h-full w-full" />
        {dragging && (
          <div className="pointer-events-none absolute inset-2 flex items-center justify-center rounded-lg border-2 border-dashed border-accent bg-bg/80 text-[15px] font-semibold text-accent">
            Drop to give the image to the agent
          </div>
        )}
      </div>
    </div>
  )
}

function StatusText({ status }: { status: TerminalStatus }) {
  if (typeof status === 'object') return <span className="text-[13px] text-attn">{status.closed}</span>

  return (
    <span className="flex items-center gap-1.5 text-[13px] text-muted">
      <span className={`size-2 rounded-full ${status === 'live' ? 'bg-ok' : 'bg-attn'}`} aria-hidden="true" />
      {status === 'live' ? 'Live' : 'Connecting…'}
    </span>
  )
}

/** How long the terminal waits for its font before opening anyway: a slow font must never keep it closed. */
const FontWaitMs = 1000

/**
 * Settles once the font's regular and bold faces are loaded, after one second at most, or at once when the browser
 * cannot load the font.
 */
function fontLoaded(font: string): Promise<unknown> {
  if (!font || typeof document.fonts?.load !== 'function') return Promise.resolve()
  let loading: Promise<unknown>
  try {
    loading = Promise.all([document.fonts.load(`13px ${font}`), document.fonts.load(`bold 13px ${font}`)]).catch(() => undefined)
  } catch {
    return Promise.resolve() // For example a font name the browser cannot read.
  }
  return Promise.race([loading, new Promise((resolve) => setTimeout(resolve, FontWaitMs))])
}
