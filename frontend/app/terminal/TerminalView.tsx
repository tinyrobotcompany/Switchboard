'use client'

import '@xterm/xterm/css/xterm.css'
import Link from 'next/link'
import { useEffect, useRef, useState } from 'react'
import { openTerminal, type TerminalStatus } from './socket'

/** One agent terminal, live and typeable (PRD CTL-02). The id comes from the address: /terminal.html?id=… */
export default function TerminalView() {
  const container = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<TerminalStatus>('connecting')

  useEffect(() => {
    const id = new URLSearchParams(window.location.search).get('id')
    if (!id) {
      // eslint-disable-next-line react-hooks/set-state-in-effect -- The address is only known in the browser.
      setStatus({ closed: 'No terminal chosen. Open one from the overview.', ended: false })
      return
    }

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
        if (typeof next === 'object' && next.ended) {
          // The agent ended and its terminal closed (issue #24), so this tab has nothing left to show. A tab the
          // browser will not close goes back to the overview instead.
          window.close()
          window.location.assign('/')
        }
      })
      const refit = () => fit.fit()
      window.addEventListener('resize', refit)
      terminal.focus()
      stop = () => {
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
  }, [])

  return (
    <div className="flex h-dvh flex-col">
      <header className="flex items-center gap-4 border-b border-line bg-surface px-6 py-2.5">
        <Link href="/" className="text-[15px] font-bold tracking-tight text-text no-underline">Switchboard</Link>
        <div className="flex-auto" />
        <StatusText status={status} />
      </header>
      <div className="min-h-0 flex-1 bg-bg p-2">
        <div ref={container} data-testid="terminal" className="h-full w-full" />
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
