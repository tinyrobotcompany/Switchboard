'use client'

import { useState } from 'react'
import { stopBackgroundShell } from './terminals'
import type { BackgroundShell } from './types'

/** Shells stay visible independently of the agent's foreground turn or question. */
export function BackgroundShells({ shells, terminalId }: { shells: BackgroundShell[]; terminalId?: string }) {
  return (
    <section aria-label="Background shells" className="flex flex-col gap-3">
      <h3 className="m-0 text-[15px] font-semibold">Background shells ({shells.length})</h3>
      <p className="m-0 text-[13px] text-muted">These commands run independently of the agent&apos;s next instruction.</p>
      {shells.length === 0 && <p className="m-0 text-muted">No background shells are listed.</p>}
      {shells.map(shell => <Shell key={shell.id} shell={shell} terminalId={terminalId} />)}
      {!terminalId && shells.length > 0 && <p className="m-0 text-[13px] text-muted">Manage these shells in their agent&apos;s terminal.</p>}
    </section>
  )
}

function Shell({ shell, terminalId }: { shell: BackgroundShell; terminalId?: string }) {
  const [confirming, setConfirming] = useState(false)
  const [sending, setSending] = useState(false)
  const [requested, setRequested] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function stop() {
    if (!terminalId) return
    setSending(true)
    setError(null)
    const failure = await stopBackgroundShell(terminalId, shell.id)
    setSending(false)
    setConfirming(false)
    setError(failure)
    setRequested(failure === null)
  }

  return (
    <div role="group" aria-label={`Shell ${shell.id}`} className="flex flex-col gap-2 rounded-lg border border-line bg-surface p-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <span className="font-mono text-xs text-muted">{shell.id}</span>
        {terminalId && !requested && !confirming && (
          <button type="button" onClick={() => setConfirming(true)} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-attn hover:bg-raised">Stop</button>
        )}
      </div>
      <pre className="m-0 whitespace-pre-wrap break-words font-mono text-[13px]">{shell.command}</pre>
      {confirming && (
        <div className="flex flex-wrap items-center gap-3 text-[13px]">
          <span>Stop this shell? The agent stays open.</span>
          <button type="button" disabled={sending} onClick={stop} className="rounded-lg bg-attn px-3 py-1.5 font-semibold text-bg disabled:opacity-50">{sending ? 'Sending…' : 'Confirm stop'}</button>
          <button type="button" disabled={sending} onClick={() => setConfirming(false)} className="rounded-lg border border-line px-3 py-1.5 disabled:opacity-50">Cancel</button>
        </div>
      )}
      {requested && <p role="status" className="m-0 text-[13px] text-muted">Stop requested · waiting for confirmation</p>}
      {error && <p role="alert" className="m-0 text-[13px] text-attn">{error}</p>}
    </div>
  )
}
