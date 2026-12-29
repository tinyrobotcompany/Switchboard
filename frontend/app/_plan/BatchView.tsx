'use client'

import { useCallback, useEffect, useRef, useState } from 'react'
import { readBatches, type Batch, type BatchState, type BatchSummary } from './api'

// The batch view (docs/rules/BA-batch-approval.md, BA20 to BA24): each batch of a plan with its issues in Simon's order
// and their state in words. It only reads.

/** BA23: how often the view reads the batches again while it is shown. */
export const BatchRefreshMs = 10_000

const secondary = 'rounded-lg border border-line px-3 py-1.5 text-[13px] text-text'

/** BA22: an issue's state in words. */
function stateText(state: BatchState, reason: string | null): string {
  switch (state) {
    case 'waiting': return 'Waiting'
    case 'starting': return 'Starting'
    case 'started': return 'Started'
    case 'skipped': return `Skipped: ${reason ?? ''}`
    case 'failed': return `Could not start: ${reason ?? ''}`
    case 'removed': return `Taken out: ${reason ?? ''}`
  }
}

/** BA23: what is read out when an issue moves on. */
const changeWords: Record<BatchState, string> = {
  waiting: 'is waiting', starting: 'is starting', started: 'has started', skipped: 'was skipped', failed: 'could not start', removed: 'was taken out',
}

/** BA21: "Batch of 3: 1 started, 2 waiting", or "Batch of 2: paused. <reason>". */
export function batchLine(batch: BatchSummary): string {
  const words: Record<BatchState, string> = { started: 'started', starting: 'starting', waiting: 'waiting', skipped: 'skipped', failed: 'could not start', removed: 'taken out' }
  const order: BatchState[] = ['started', 'starting', 'waiting', 'skipped', 'failed', 'removed']
  const parts = order.filter((state) => (batch.counts[state] ?? 0) > 0).map((state) => `${batch.counts[state]} ${words[state]}`)
  return `Batch of ${batch.issues}: ${batch.paused !== null ? `paused. ${batch.paused}` : parts.join(', ')}`
}

export function BatchView({ planId, onClose, heading = true }: { planId: string; onClose: () => void; heading?: boolean }) {
  const [batches, setBatches] = useState<Batch[] | null>(null)
  const [failed, setFailed] = useState(false)
  const [change, setChange] = useState('')
  const reading = useRef(false)
  const last = useRef<Map<string, BatchState> | null>(null)
  const title = useRef<HTMLHeadingElement>(null)

  // BA23: a read under way is never overlapped; a failed read keeps what was shown.
  const read = useCallback(async () => {
    if (reading.current) return
    reading.current = true
    try {
      const result = await readBatches(planId)
      if ('error' in result) {
        setFailed(true)
        return
      }
      setFailed(false)
      const now = new Map<string, BatchState>()
      for (const batch of result.batches) if (!batch.unreadable) for (const item of batch.issues) now.set(`${batch.name}#${item.issue}`, item.state)
      if (last.current !== null) {
        const moved = [...now].filter(([key, state]) => last.current!.has(key) && last.current!.get(key) !== state)
        if (moved.length > 0) setChange(moved.map(([key, state]) => `#${key.split('#')[1]} ${changeWords[state]}.`).join(' '))
      }
      last.current = now
      setBatches(result.batches)
    } finally {
      reading.current = false
    }
  }, [planId])

  useEffect(() => {
    if (heading) title.current?.focus()
  }, [heading])
  useEffect(() => {
    void read()
    const timer = setInterval(() => void read(), BatchRefreshMs)
    return () => clearInterval(timer)
  }, [read])

  return (
    <section aria-labelledby="batches-title" className="flex flex-col gap-4 rounded-xl border border-line bg-surface px-6 py-5">
      <h2 id="batches-title" ref={title} tabIndex={-1} className={heading ? 'm-0 text-[20px] font-bold' : 'm-0 text-[16px] font-semibold'}>Batches</h2>
      <p role="status" aria-label="Batch changes" aria-live="polite" className="sr-only">{change}</p>
      {failed && <p className="m-0 text-sm text-attn">Could not read the batches. Showing the last read.</p>}
      {batches === null && !failed && <p className="m-0 text-muted">Reading the batches…</p>}
      {batches !== null && batches.length === 0 && <p className="m-0 text-muted">This plan has no batch yet.</p>}
      {batches?.map((batch) => <BatchItems key={batch.name} batch={batch} />)}
      <div className="flex flex-wrap gap-2">
        <button type="button" className={secondary} onClick={() => void read()}>Refresh</button>
        <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
      </div>
    </section>
  )
}

function BatchItems({ batch }: { batch: Batch }) {
  if (batch.unreadable) {
    return <p className="m-0 text-sm text-attn">This batch cannot be read, so no batch starts anything until it is fixed.</p>
  }
  const finished = !batch.issues.some((item) => item.state === 'waiting' || item.state === 'starting')
  return (
    <div className="flex flex-col gap-2">
      {batch.paused !== null && <p className="m-0 text-sm font-semibold text-attn">Paused: {batch.paused.reason} Nothing more starts from this batch.</p>}
      {batch.paused === null && finished && <p className="m-0 text-sm text-muted">Finished.</p>}
      <ol className="m-0 flex list-none flex-col gap-1 p-0">
        {batch.issues.map((item, index) => (
          <li key={item.issue} className="grid grid-cols-[2rem_4rem_minmax(0,1fr)_auto] items-baseline gap-2 text-[14px]">
            <span className="text-muted">{index + 1}</span>
            <span className="font-mono">#{item.issue}</span>
            <span className="truncate">{item.title ?? ''}</span>
            <span className={item.state === 'failed' || item.state === 'skipped' ? 'text-attn' : 'text-text'}>{stateText(item.state, item.reason)}</span>
          </li>
        ))}
      </ol>
    </div>
  )
}
