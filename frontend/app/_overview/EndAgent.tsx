'use client'

import { useState } from 'react'
import { stopTerminal } from './terminals'

/**
 * Ends an agent Switchboard runs, after Simon confirms (PRD CTL-03). Leaving an agent is only moving away from it: it
 * keeps running and its terminal stays in the sidebar. Ending it is this explicit action (Simon's review, 2026-12-07).
 */
export function EndAgent({ terminalId, onEnded }: { terminalId: string; onEnded: () => void }) {
  const [confirming, setConfirming] = useState(false)
  const [ending, setEnding] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function end() {
    setEnding(true)
    const failure = await stopTerminal(terminalId)
    setEnding(false)
    setConfirming(false)
    setError(failure)
    if (failure === null) onEnded()
  }

  return (
    <>
      {confirming ? (
        <>
          <span className="text-[13px] text-attn">
            End this agent? Its terminal closes; the conversation stays in its logs, so you can continue it later.
          </span>
          <button type="button" onClick={end} disabled={ending} className="rounded-lg bg-attn px-3 py-1 text-[13px] font-semibold text-bg disabled:opacity-50">
            Yes, end it
          </button>
          <button type="button" onClick={() => setConfirming(false)} className="rounded-lg border border-line px-3 py-1 text-[13px]">Cancel</button>
        </>
      ) : (
        <button type="button" onClick={() => setConfirming(true)} className="rounded-lg border border-line px-3 py-1 text-[13px] text-muted hover:bg-raised">
          End agent
        </button>
      )}
      {error && <p role="alert" className="m-0 w-full text-[13px] text-attn">{error}</p>}
    </>
  )
}
