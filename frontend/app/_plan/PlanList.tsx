'use client'

import { refusalText } from '../_overview/refusal'
import { useState } from 'react'
import type { PlanEntry, ReadFailure } from './api'
import { describeStep, stepTitle, summariseAll, type PlanSummary, type StepMark } from './progress'
import { PlanBoundary } from './PlanBoundary'
import { StartPlan } from './StartPlan'

/**
 * The Plan tab's list of plans (PUI-01, WF-07, mockup screen 1) and the start form (PIX-01).
 * `plans` is null until the first answer; `failure` says why the latest read did not work.
 */
export function PlanList({ plans, failure, recentProjects = [], onChanged }: {
  plans: PlanEntry[] | null
  /** Why the latest read failed, or null when it worked. */
  failure: ReadFailure | null
  /** Folders Simon worked in recently, from the session overview. */
  recentProjects?: string[]
  onChanged: () => void
}) {
  const [starting, setStarting] = useState(false)
  // Folders of the plans already listed, so the start form can offer them. Read outside the cards' boundary, so read
  // with care: nothing here may stop New plan or the form from showing.
  const folders = [...new Set([...(plans ?? []).flatMap((entry) => (entry.plan?.repository?.path ? [entry.plan.repository.path] : [])), ...recentProjects])]
  const started = () => {
    setStarting(false)
    onChanged()
  }

  return (
    <main className="mx-auto flex w-full max-w-[1180px] flex-col gap-6 px-8 pb-10 pt-8">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2 className="m-0 mb-1.5 text-[26px] font-bold">Plans</h2>
          <p className="m-0 text-muted">Each plan follows the standard workflow: planning steps, then build.</p>
        </div>
        {/* Not signed in: nothing can be started either, as nothing can be read. */}
        {!starting && failure?.kind !== 'notSignedIn' && ((plans !== null && plans.length > 0) || failure !== null) && (
          <button type="button" onClick={() => setStarting(true)} className="rounded-lg bg-accent px-4 py-2.5 font-semibold text-bg">
            New plan
          </button>
        )}
      </div>

      {failure && (
        <p role="alert" className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
          {failureText(failure)}
        </p>
      )}

      {starting && <StartPlan folders={folders} onStarted={started} onCancel={() => setStarting(false)} />}

      {plans === null && !failure && <p className="m-0 text-muted">Loading plans…</p>}

      {plans !== null && plans.length === 0 && !starting && (
        <div className="flex flex-col items-start gap-3 rounded-xl border border-dashed border-line px-6 py-8">
          <p className="m-0 text-lg font-semibold">No plans yet</p>
          <p className="m-0 text-muted">
            Start one with an idea and a repository. A planner agent then asks its questions here, and you approve each step.
          </p>
          <button type="button" onClick={() => setStarting(true)} className="rounded-lg bg-accent px-4 py-2.5 font-semibold text-bg">
            Start a plan
          </button>
        </div>
      )}

      {/* Only the cards: the header, New plan, the failure banner and a half-typed form survive what a card cannot render. */}
      {plans !== null && plans.length > 0 && (
        <PlanBoundary resetKey={plans}>
          <PlanCards plans={plans} />
        </PlanBoundary>
      )}
    </main>
  )
}

function PlanCards({ plans }: { plans: PlanEntry[] }) {
  return (
    <ul aria-label="Plans" className="m-0 flex list-none flex-col gap-3 p-0">
      {summariseAll(plans).map((plan) => <li key={plan.id}><PlanCard plan={plan} /></li>)}
    </ul>
  )
}

function failureText(failure: ReadFailure): string {
  if (failure.kind === 'notSignedIn') return 'Switchboard could not sign this page in: the Sessions tab says why.'
  if (failure.kind === 'signedOut') return 'Could not read the plans. If Switchboard restarted, use the tab it opened.'
  return failure.status === null ? 'Could not read the plans.' : refusalText(failure.status, 'read the plans')
}

function PlanCard({ plan }: { plan: PlanSummary }) {
  const waiting = plan.state.kind === 'waiting'
  return (
    <article className={`grid grid-cols-1 items-center gap-4 rounded-xl border bg-surface px-5 py-[18px] md:grid-cols-[minmax(0,2fr)_minmax(0,3fr)_minmax(0,1fr)] md:gap-5 ${waiting ? 'border-attn' : 'border-line'}`}>
      <div className="min-w-0">
        {/* Written by an agent, so shown as text only (PSEC-05). */}
        <p className="m-0 line-clamp-2 break-words text-[15px] font-semibold">{plan.idea}</p>
        <p className="m-0 mt-1 flex flex-wrap gap-x-2 font-mono text-xs text-muted [&>span+span]:before:mr-2 [&>span+span]:before:content-['·']">
          <span>{plan.repository.label}</span>
          {plan.repository.isNew && <span>new repository</span>}
          {plan.repository.path && <span className="truncate">{plan.repository.path}</span>}
        </p>
        {plan.unreadable && <p className="m-0 mt-1 text-[13px] text-attn">This plan&apos;s file could not be read</p>}
      </div>
      <div className="min-w-0">
        <StepBar steps={plan.steps} waiting={waiting} />
        <p className="m-0 mt-2 text-[13px] text-muted">{plan.current ? stepTitle(plan.current) : 'All steps done'}</p>
        {plan.nextApproval && <p className="m-0 mt-1 text-xs text-muted">Next approval {plan.nextApproval.id}: {plan.nextApproval.what}</p>}
      </div>
      <PlanBadge plan={plan} />
    </article>
  )
}

/** One segment per workflow step; the current one is marked, and named for a screen reader (WF-07). */
function StepBar({ steps, waiting }: { steps: StepMark[]; waiting: boolean }) {
  return (
    <ol aria-label="Steps" className="m-0 flex list-none gap-[3px] p-0">
      {steps.map((step) => (
        <li key={step.id} aria-current={step.current ? 'step' : undefined} title={describeStep(step)}
          className={`h-1.5 flex-1 rounded-[3px] ${segmentColour(step, waiting)}`}>
          <span className="sr-only">{describeStep(step)}</span>
        </li>
      ))}
    </ol>
  )
}

function segmentColour(step: StepMark, waiting: boolean): string {
  if (step.current) return waiting ? 'bg-attn' : 'bg-working'
  if (step.status === 'done') return 'bg-ok'
  if (step.status === 'notApplicable') return 'bg-ok/40'
  return 'bg-line'
}

function PlanBadge({ plan }: { plan: PlanSummary }) {
  const { state } = plan
  if (state.kind === 'waiting') {
    return (
      <div className="flex flex-col items-start gap-1 md:items-end md:text-right">
        <span className="whitespace-nowrap rounded-full bg-attn-tint px-3 py-1 text-[13px] font-semibold text-attn">{state.label}</span>
        {state.detail && <span className="text-xs text-muted">{state.detail}</span>}
      </div>
    )
  }
  if (state.kind === 'building') {
    return <span className="justify-self-start whitespace-nowrap rounded-full bg-codex-tint px-3 py-1 text-[13px] font-semibold text-codex md:justify-self-end">Building</span>
  }
  if (state.kind === 'unreadable') return <span className="text-[13px] font-semibold text-attn md:justify-self-end">Could not be read</span>
  if (state.kind === 'done') return <span className="text-[13px] font-semibold text-ok md:justify-self-end">Done</span>
  return <span className="text-[13px] text-muted md:justify-self-end">Planner working</span>
}
