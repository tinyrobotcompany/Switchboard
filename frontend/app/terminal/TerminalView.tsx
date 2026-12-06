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
    // xterm.js needs the browser, so it loads only here, never in the static export's pre-render.
    Promise.all([import('@xterm/xterm'), import('@xterm/addon-fit')]).then(([{ Terminal }, { FitAddon }]) => {
      if (stopped || !container.current) return

      const font = getComputedStyle(document.documentElement).getPropertyValue('--font-jetbrains-mono').trim()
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
