'use client'

import { useCallback, useEffect, useRef, useState } from 'react'
import { Confirm } from './ApprovalReview'
import { BatchView } from './BatchView'
import { approveBatch, readBoard, sendDecision, type PickerBoard, type PlanEntry } from './api'
import { approvesBatch } from './progress'

// The A6 picker (docs/rules/BA-batch-approval.md, BA4 to BA14): Simon chooses Ready issues, puts them in his order and
// approves them; the batch starter then starts them, at most 2 at a time.

const MaxBatch = 20 // BA8
const TextMax = 4000
const primary = 'rounded-lg bg-accent px-4 py-2 text-[14px] font-semibold text-bg disabled:opacity-60 aria-disabled:opacity-60'
const secondary = 'rounded-lg border border-line px-3 py-1.5 text-[13px] text-text disabled:opacity-60 aria-disabled:opacity-60'

type Read = { kind: 'reading' } | { kind: 'failed'; message: string } | { kind: 'board'; board: PickerBoard }
type Asking = 'approve' | 'changes' | null
/** Why nothing more can be sent from this view (BA14), or what was sent (BA12). */
type Ending = { kind: 'ended'; text: string } | { kind: 'approved'; notice: string | null } | { kind: 'changes'; notice: string | null } | null

function ordinal(n: number): string {
  const tens = n % 100
  if (tens >= 11 && tens <= 13) return `${n}th`
  return `${n}${['th', 'st', 'nd', 'rd'][n % 10] ?? 'th'}`
}

export function BatchPicker({ entry, planId, onClose }: { entry: PlanEntry | null; planId: string; onClose: () => void }) {
  const repository = entry?.plan.repository.name ?? ''
  const [read, setRead] = useState<Read>({ kind: 'reading' })
  const [order, setOrder] = useState<number[]>([])
  const [said, setSaid] = useState('')
  const [asking, setAsking] = useState<Asking>(null)
  const [sending, setSending] = useState(false)
  const [refusal, setRefusal] = useState<string | null>(null)
  const [ending, setEnding] = useState<Ending>(null)
  const [changesOpen, setChangesOpen] = useState(false)
  const [comment, setComment] = useState('')
  const [revision, setRevision] = useState<number | null>(entry?.plan.revision ?? null)
  const [updated, setUpdated] = useState(false)
  const title = useRef<HTMLHeadingElement>(null)
  const list = useRef<HTMLOListElement>(null)
  const approveButton = useRef<HTMLButtonElement>(null)
  const sendButton = useRef<HTMLButtonElement>(null)
  const focusAfter = useRef<{ issue: number; direction: 'up' | 'down' } | null>(null)
  const [ownSend, setOwnSend] = useState(false)

  /** BA4, BA13: reads the board; the order keeps only the issues still Ready and free. */
  const latest = useRef(0)
  const load = useCallback(async () => {
    const mine = ++latest.current
    const result = await readBoard(repository)
    if (mine !== latest.current) return // A newer read was started: its answer is the one shown.
    if ('error' in result) {
      setRead({ kind: 'failed', message: result.error })
      return
    }
    const free = new Set(result.board.items.filter((item) => item.status === 'ready' && !result.board.inBatch.includes(item.number)).map((item) => item.number))
    setOrder((kept) => kept.filter((issue) => free.has(issue)))
    setRead({ kind: 'board', board: result.board })
  }, [repository])

  useEffect(() => title.current?.focus(), [])
  // BA4: the board is read when the picker opens, and again for each new revision of the plan (APU19).
  useEffect(() => {
    void Promise.resolve().then(load) // Its state changes come with the board's answer, never during the effect.
  }, [load, revision])

  // BA14: what changed underneath while the picker is open, adjusted during render. A read during or after this view's
  // own send never counts.
  if (ending === null && !sending && !ownSend) {
    const waitsHere = entry !== null && !entry.unreadable && approvesBatch(entry.plan, entry.workflow)
    const text = entry === null ? 'This plan is no longer there.' : entry.unreadable ? 'This plan cannot be read right now.'
      : !waitsHere ? 'This plan no longer waits for A6.' : (entry.sent ?? []).includes('A6') ? 'A decision on A6 is already sent.' : null
    if (text !== null) {
      setEnding({ kind: 'ended', text })
      setAsking(null)
    } else if (entry !== null && revision !== null && entry.plan.revision !== revision) {
      setRevision(entry.plan.revision)
      setAsking(null)
      setUpdated(true)
      setRead({ kind: 'reading' })
    }
  }

  // BA26: closing a dialog gives focus back to the button that opened it.
  const opened = useRef<Asking>(null)
  useEffect(() => {
    if (asking !== null) {
      opened.current = asking
      return
    }
    if (opened.current !== null && ending === null && !sending) {
      ;(opened.current === 'approve' ? approveButton.current : sendButton.current)?.focus()
    }
    opened.current = null
  }, [asking, ending, sending])

  useEffect(() => {
    const target = focusAfter.current
    if (target === null || list.current === null) return
    focusAfter.current = null
    const find = (direction: string) => list.current!.querySelector<HTMLButtonElement>(`button[data-move="${target.issue}-${direction}"]`)
    const same = find(target.direction)
    const other = find(target.direction === 'up' ? 'down' : 'up')
    ;(same?.getAttribute('aria-disabled') === 'true' ? other : same)?.focus()
  })

  const board = read.kind === 'board' ? read.board : null
  const ready = board?.items.filter((item) => item.status === 'ready') ?? []
  const titleOf = (issue: number) => board?.items.find((item) => item.number === issue)?.title ?? ''
  const blocked = board === null || board.truncated || !board.canStart || ready.length === 0
  const canApprove = !blocked && order.length > 0 && !sending && ending === null

  const toggle = (issue: number) => {
    if (sending || ending !== null || board === null || board.inBatch.includes(issue)) return // BA5: a held issue is never chosen.
    setOrder((current) => current.includes(issue) ? current.filter((n) => n !== issue) : current.length >= MaxBatch ? current : [...current, issue])
  }

  const move = (issue: number, direction: 'up' | 'down') => {
    const at = order.indexOf(issue)
    const to = direction === 'up' ? at - 1 : at + 1
    if (sending || at < 0 || to < 0 || to >= order.length) return
    const next = [...order]
    next.splice(at, 1)
    next.splice(to, 0, issue)
    setOrder(next)
    setSaid(`#${issue} is now ${ordinal(to + 1)} of ${next.length}.`)
    focusAfter.current = { issue, direction }
  }

  const closeDialog = () => setAsking(null)

  const approve = async () => {
    if (revision === null) return
    setSending(true)
    setRefusal(null)
    setOwnSend(true)
    const result = await approveBatch(planId, revision, order)
    setSending(false)
    setAsking(null)
    if ('error' in result) {
      setOwnSend(false)
      setRefusal(result.error)
      return
    }
    setEnding({ kind: 'approved', notice: 'message' in result ? result.message : null }) // CP7: a planner that was not told
  }

  const requestChanges = async () => {
    if (revision === null) return
    setSending(true)
    setRefusal(null)
    setOwnSend(true)
    const result = await sendDecision(planId, revision, { kind: 'requestChanges', target: 'A6', text: comment })
    setSending(false)
    setAsking(null)
    if ('error' in result) {
      setOwnSend(false)
      setRefusal(result.error)
      return
    }
    setEnding({ kind: 'changes', notice: 'message' in result ? result.message : null })
  }

  const notReady = (board?.items.length ?? 0) - ready.length
  const refusedIssue = refusal !== null && /is no longer Ready|is not an open issue/.test(refusal)
  const full = order.length >= MaxBatch

  return (
    <section aria-labelledby="picker-title" className="flex flex-col gap-4 rounded-xl border border-line bg-surface px-6 py-5">
      <h2 id="picker-title" ref={title} tabIndex={-1} className="m-0 text-[20px] font-bold">A6: choose the issues to build</h2>
      <p aria-live="polite" className="sr-only">{said}</p>

      {ending?.kind === 'approved' && <>
        <p role="status" className="m-0 text-[15px] font-semibold">A6 is approved. Switchboard is starting the first issues.</p>
        {ending.notice !== null && <p className="m-0 text-sm text-attn">{ending.notice}</p>}
        <BatchView planId={planId} onClose={onClose} heading={false} />
      </>}
      {ending?.kind === 'changes' && <>
        <p role="status" className="m-0 text-[15px] font-semibold">Your request for changes is sent. Nothing starts from A6.</p>
        {ending.notice !== null && <p className="m-0 text-sm text-attn">{ending.notice}</p>}
        <button type="button" className={`${secondary} self-start`} onClick={onClose}>Back to plans</button>
      </>}
      {ending?.kind === 'ended' && <>
        <p role="status" className="m-0 text-[15px] font-semibold">{ending.text}</p>
        {order.length > 0 && <div className="rounded-lg border border-dashed border-line px-4 py-3">
          <p className="m-0 text-xs font-semibold uppercase text-muted">Not sent</p>
          <p className="m-0 text-[14px]">Build order: {order.map((issue) => `#${issue}`).join(', ')}</p>
        </div>}
        <button type="button" className={`${secondary} self-start`} onClick={onClose}>Back to plans</button>
      </>}

      {ending === null && <>
        {updated && <p className="m-0 text-sm text-muted">The planner updated the plan. These are the issues as they are now.</p>}
        <p className="m-0 text-[14px]">Switchboard starts these in this order, at most 2 at a time. Each Agent in Chief asks you about its issue first.</p>
        {read.kind === 'reading' && <p className="m-0 text-muted">Reading the issues of {repository}…</p>}
        {read.kind === 'failed' && <div className="flex flex-col items-start gap-2">
          <p role="alert" className="m-0 text-attn">{read.message}</p>
          <button type="button" className={secondary} onClick={() => { setRead({ kind: 'reading' }); void load() }}>Try again</button>
        </div>}
        {board !== null && <>
          {board.truncated && <p className="m-0 text-sm text-attn">The board shows only the first 200 open issues, so A6 cannot be given here.</p>}
          {!board.canStart && <p className="m-0 text-sm text-attn">Switchboard knows no folder of {repository}, so it cannot start an Agent in Chief there.</p>}
          {ready.length === 0
            ? <p className="m-0">{repository} has no Ready issue.</p>
            : <ul className="m-0 flex list-none flex-col gap-1 p-0">
              {ready.map((item) => {
                const held = board.inBatch.includes(item.number)
                const checked = order.includes(item.number)
                return (
                  <li key={item.number} className="flex flex-wrap items-baseline gap-2 text-[14px]">
                    <input type="checkbox" aria-label={`Build #${item.number}`} checked={checked}
                      aria-disabled={held || sending || (full && !checked) || undefined}
                      onChange={() => { if (!(full && !checked)) toggle(item.number) }} />
                    <span className="font-mono">#{item.number}</span>
                    <span>{item.title}</span>
                    {item.priority !== null && <span className="rounded bg-line px-1.5 text-xs">{item.priority}</span>}
                    {held && <span className="text-xs text-muted">Already waiting in a batch.</span>}
                  </li>
                )
              })}
            </ul>}
          {notReady > 0 && <p className="m-0 text-sm text-muted">{notReady === 1 ? '1 other open issue is not Ready.' : `${notReady} other open issues are not Ready.`}</p>}
          {full && <p className="m-0 text-sm text-muted">A batch holds at most 20 issues.</p>}
        </>}

        <div className="flex flex-col gap-2">
          <h3 className="m-0 text-[15px] font-semibold">Build order</h3>
          <ol ref={list} aria-label="Build order" className="m-0 flex list-decimal flex-col gap-1 pl-6">
            {order.map((issue, index) => (
              <li key={issue} className="text-[14px]">
                <span className="font-mono">#{issue}</span> {titleOf(issue)}{' '}
                <button type="button" data-move={`${issue}-up`} className={secondary} aria-disabled={index === 0 || sending || undefined}
                  onClick={() => move(issue, 'up')}>Move #{issue} up</button>{' '}
                <button type="button" data-move={`${issue}-down`} className={secondary} aria-disabled={index === order.length - 1 || sending || undefined}
                  onClick={() => move(issue, 'down')}>Move #{issue} down</button>
              </li>
            ))}
          </ol>
          {order.length === 0 && <p className="m-0 text-sm text-muted">Check the issues to build, in the order they should start.</p>}
        </div>

        {refusal !== null && <div className="flex flex-col items-start gap-2">
          <p role="alert" className="m-0 text-attn">{refusal}</p>
          {refusedIssue && <button type="button" className={secondary} onClick={() => { setRefusal(null); setRead({ kind: 'reading' }); void load() }}>Read the board again</button>}
        </div>}

        <div className="flex flex-wrap gap-2">
          <button ref={approveButton} type="button" className={primary} aria-disabled={!canApprove || undefined}
            onClick={() => { if (canApprove) setAsking('approve') }}>Approve A6</button>
          <button type="button" className={secondary} disabled={sending} onClick={() => setChangesOpen(true)}>Request changes</button>
          <button type="button" className={secondary} disabled={sending} onClick={onClose}>Back to plans</button>
        </div>
        {changesOpen && <div className="flex flex-col gap-2">
          <label className="flex flex-col gap-1 text-[14px]">What should change?
            <textarea value={comment} maxLength={TextMax * 2} onChange={(event) => setComment(event.target.value)}
              className="min-h-24 rounded-lg border border-line bg-bg p-2 text-text" />
          </label>
          <p className="m-0 text-xs text-muted">{comment.length.toLocaleString('en')} of 4,000 characters</p>
          <button ref={sendButton} type="button" className={`${primary} self-start`} aria-disabled={comment.trim() === '' || comment.length > TextMax || sending || undefined}
            onClick={() => { if (comment.trim() !== '' && comment.length <= TextMax) setAsking('changes') }}>Send</button>
        </div>}
      </>}

      {asking === 'approve' && ending === null && (
        <Confirm title={`Approve ${order.length} ${order.length === 1 ? 'issue' : 'issues'} for building?`} confirm="Approve" sending={sending}
          onCancel={closeDialog} onConfirm={() => void approve()}
          text={<>
            <ol className="m-0 flex flex-col gap-0.5 pl-5">{order.map((issue) => <li key={issue}>#{issue} {titleOf(issue)}</li>)}</ol>
            <p className="m-0">Each starts as soon as fewer than 2 runs are going.</p>
          </>} />
      )}
      {asking === 'changes' && ending === null && (
        <Confirm title="Request changes to A6?" confirm="Send request" sending={sending} onCancel={closeDialog} onConfirm={() => void requestChanges()}
          text="The planner then changes the plan. Nothing starts from A6." />
      )}
    </section>
  )
}
