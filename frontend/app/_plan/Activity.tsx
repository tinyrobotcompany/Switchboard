import { useEffect, useState } from 'react'
import type { PlanEntry, PlanReplyItem, SendResult } from './api'

export const complete = 'Technology approved. The next step is drafting the PRD.'
export const prdComplete = 'PRD approved. Continue with the planner to draft architecture decisions.'
export const backlogComplete = 'Backlog approved. S9 is complete. Nothing has been published to GitHub yet.'
export const decisionsComplete = 'Architecture decisions approved. S7 is complete.'
export type Receipt = {
  revision: number
  result: Exclude<SendResult, {error: string}>
  kind: PlanReplyItem['kind']
  targets: string[]
  batchSize?: number
  backlog?: boolean
}

export function Activity({ label, startedAt }: { label: string; startedAt?: string }) {
  const [seconds, setSeconds] = useState(() => elapsed(startedAt))
  useEffect(() => {
    if (!startedAt) return
    const timer = setInterval(() => setSeconds(elapsed(startedAt)), 1000)
    return () => clearInterval(timer)
  }, [startedAt])
  return (
    <span className="inline-flex items-center gap-2 rounded-full bg-working/15 px-3 py-1.5 text-sm font-semibold text-working">
      <span aria-hidden="true" className="size-4 shrink-0 rounded-full border-2 border-current border-r-transparent motion-safe:animate-spin" />
      <span role="status">{label}</span>{seconds !== null && <span className="tabular-nums"> · {seconds} s</span>}
    </span>
  )
}

function elapsed(at?: string) {
  const start = Date.parse(at ?? '')
  return Number.isFinite(start) ? Math.max(0, Math.floor((Date.now() - start) / 1000)) : null
}

export function decisionTitle(kind: Receipt['kind'], approval: string, backlog = false) {
  if (kind === 'approve' && backlog) return 'You approved the backlog'
  if (kind === 'approve' && approval === 'A3') return 'You approved the architecture decisions'
  if (kind === 'approve' && approval === 'A2') return 'You approved the PRD'
  return kind === 'approve' ? 'You approved the tech stack' : 'You asked for changes'
}

export function Delivery({ receipt, remaining = false, ended = false }: { receipt: Receipt; remaining?: boolean; ended?: boolean }) {
  const { kind, targets, result } = receipt
  const decision = kind === 'approve' || kind === 'requestChanges'
  const count = receipt.batchSize ?? targets.length
  const title = kind === 'followUpsDone' ? 'You finished the follow-up questions.'
    : kind === 'moreFollowUps' ? 'You asked for another question.'
    : `${result.notice === 'sent' ? 'Sent' : 'Saved'} ${count} ${count === 1 ? 'answer' : 'answers'}.`
  return (
    <div className="flex flex-col items-start gap-1 text-sm">
      {!decision && <strong>{title}</strong>}
      {'message' in result ? <span role="status">{result.message}</span>
        : ended ? <span role="status">Saved. Its planner has ended. Connect a planner to continue.</span>
        : result.notice === 'waiting' ? <span>Saved. The planner is told once it finishes what it is doing.</span>
          : remaining ? null : <>
            <Activity label={decision ? 'Sent. The planner is reading your decision.' : 'Planner working'} />
            {decision && <span>{receipt.backlog ? (kind === 'approve' ? 'Waiting for the planner to record backlog approval.' : 'The planner will revise the backlog.') : targets[0] === 'A3' ? (kind === 'approve' ? 'Waiting for the planner to record A3.' : 'The planner will revise the decisions.') : targets[0] === 'A2' ? (kind === 'approve' ? 'Waiting for the planner to record PRD approval.' : 'The planner revises the PRD for your next review.') : kind === 'approve' ? complete : 'Next: the planner revises the stack review. You will review it again.'}</span>}
            {!decision && <span>{kind === 'followUpsDone' ? 'The stack review comes next.'
              : kind === 'moreFollowUps' ? 'The next question will appear here.'
              : 'The card will change when there are follow-up questions or the next step starts.'} Nothing to do now.</span>}
          </>}
    </div>
  )
}

/** Comments can advance the revision without opening a new approval (AR1). */
export function pending({ plan, unreadable }: PlanEntry, receipt: Receipt) {
  const wait = plan.waitingFor
  if (unreadable || plan.revision < receipt.revision) return false
  return wait?.kind === 'approval'
    ? receipt.targets.includes(wait.approval) && (wait.approvalRevision ?? plan.revision) <= receipt.revision
    : plan.revision === receipt.revision
}

export function withReceipts(plans: PlanEntry[], receipts: Map<string, Receipt>): PlanEntry[] {
  return plans.map(entry => {
    const receipt = receipts.get(entry.plan?.id)
    if (!receipt || !pending(entry, receipt)) return entry
    return { ...entry, sent: [...new Set([...(entry.sent ?? []), ...receipt.targets])] }
  })
}
