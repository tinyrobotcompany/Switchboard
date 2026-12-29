'use client'

import { planDate } from './planDate'
import { refusalText } from '../_overview/refusal'
import { useEffect, useId, useRef, useState } from 'react'
import { readTerminals, type OwnedTerminal } from '../_overview/terminals'
import { changePlan, connectPlanner, type ArchivedPlan, type PlanEntry, type ReadFailure, type StartingPlan } from './api'
import { withReceipts, pending, Activity, Delivery, complete, prdComplete, backlogComplete, decisionsComplete, decisionTitle, type Receipt } from './Activity'
import { AnswerForm } from './AnswerForm'
import { BatchPicker } from './BatchPicker'
import { BatchView, batchLine } from './BatchView'
import { ApprovalReview } from './ApprovalReview'
import { clearDraft } from './answers'
import { describeStep, stepTitle, summarise, type PlanSummary, type StepMark } from './progress'
import { PlanBoundary } from './PlanBoundary'
import { StartPlan } from './StartPlan'

/**
 * The Plan tab's list of plans (PUI-01, WF-07, mockup screen 1) and the start form (PIX-01).
 * `plans` is null until the first answer; `failure` says why the latest read did not work.
 */
export function PlanList({ plans, folderExample, receiptState, starting: startingPlans = [], archived = [], failure, recentProjects = [], onChanged, liveTerminals = null, liveReadAt = null, endedPlanners = new Map<string, number>(), plannerNote = null, onOpenPlanner = () => {}, onOpenFactory = () => {}, factoryBusy = false }: {
  plans: PlanEntry[] | null
  /** OIF3: shows the Factory tab with this repository's board; unavailable while the board is busy (OIF6). */
  onOpenFactory?: (repository: string) => void
  factoryBusy?: boolean
  receiptState?: ReturnType<typeof useReceipts>
  /** Plans started whose planner has not written plan.json yet (#197), shown at once as starting. */
  starting?: StartingPlan[]
  /** Plans Simon archived, listed folded below the others (2026-12-16). */
  archived?: ArchivedPlan[]
  /** Why the latest read failed, or null when it worked. */
  failure: ReadFailure | null
  folderExample?: string
  /** Folders Simon worked in recently, from the session overview. */
  recentProjects?: string[]
  onChanged: () => void
  /** The terminals running now, or null until Sessions has read them: a planner not among them has ended (#197). */
  liveTerminals?: string[] | null
  /** When that list was read (ms since the epoch): a planner started after it is not known to have ended (#197, B4e). */
  liveReadAt?: number | null
  /** Planners found gone when Simon tried to open them, with when that check began (#197, B4f). */
  endedPlanners?: ReadonlyMap<string, number>
  /** What became of Simon's last try to open a planner, when it did not open: shown on its card. */
  plannerNote?: { terminal: string; text: string } | null
  /** Shows Sessions with this planner's terminal open (#197, B4); `startedAt` for a plan still starting. */
  onOpenPlanner?: (terminal: string, startedAt?: string) => void
}) {
  const [starting, setStarting] = useState(false)
  // The plan whose questions Simon is answering here (#173), shown in place of the list.
  const [answering, setAnswering] = useState<string | null>(null)
  // The plan whose planner Simon just connected: its card's main action takes focus once it shows (CP15).
  const [connected, setConnected] = useState<{ planId: string; terminal: string } | null>(null)
  // A plan that left the list drops the request (CP15); its card clears it once a read shows its recorded planner.
  if (connected !== null && plans !== null && !plans.some((entry) => entry.plan?.id === connected.planId)) setConnected(null)
  // A reconnect replaces the private start record. Keep the date already shown for each
  // continuously listed plan, even while the answer form or review replaces the cards.
  const [dates, setDates] = useState(readDates)
  useEffect(() => {
    if (!plans) return
    try {
      // Share recorded starts across tabs on this origin, retaining only listed IDs.
      const retained = readDates()
      const starts = plans.flatMap(({ plan, startedAt }) => {
        const at = startedAt ?? retained.get(plan?.id)
        return plan?.id && at ? [[plan.id, at]] : []
      })
      if (starts.length) localStorage.setItem('plan-start-dates', JSON.stringify(starts))
      else if (retained.size) localStorage.removeItem('plan-start-dates')
    }
    catch { /* Storage is optional. The in-memory order still survives polling. */ }
  }, [plans])
  const currentDates = new Map<string, string>()
  for (const { plan, startedAt } of plans ?? []) {
    const at = startedAt ?? dates.get(plan?.id) ?? plan?.history?.[0]?.at
    if (at && plan?.id) currentDates.set(plan.id, at)
  }
  if (plans && (dates.size !== currentDates.size || [...currentDates].some(([id, at]) => dates.get(id) !== at))) {
    setDates(currentDates)
  }
  const localReceipts = useReceipts()
  const [receipts, setReceipts] = receiptState ?? localReceipts
  const focusId = useRef<string | null>(null)
  const list = useRef<HTMLElement>(null)
  useEffect(() => {
    if (!focusId.current) return
    const cards = list.current?.querySelectorAll<HTMLElement>('[data-plan-id]')
    const card = Array.from(cards ?? []).find(node => node.dataset.planId === focusId.current)
    const target = card ?? list.current?.querySelector('h2')
    target?.focus()
    focusId.current = null
  })
  const saved = (id: string, receipt: Receipt) => {
    setReceipts(previous => {
      const earlier = previous.get(id)
      const pending = earlier?.revision === receipt.revision ? earlier.targets : []
      return new Map(previous).set(id, {
        ...receipt,
        batchSize: receipt.targets.length,
        targets: [...new Set([...pending, ...receipt.targets])],
      })
    })
    onChanged()
  }
  // The POST can finish before the first list refresh. Never offer its targets in that gap.
  const visible = withReceipts(plans ?? [], receipts)
  const answeringEntry = visible.find((entry) => entry.plan?.id === answering) ?? null
  const answeringPlan = answeringEntry?.plan ?? null
  // The approval whose stack review Simon is reading here (APU1), shown in place of the list. It stays open when its
  // plan changes or leaves the list, so he sees what happened and keeps a comment he typed (APU12).
  const [reviewing, setReviewing] = useState<{ planId: string; approval: string; output: string } | null>(null)
  const reviewingEntry = reviewing === null ? null : (plans ?? []).find((entry) => entry.plan?.id === reviewing.planId) ?? null
  // BA4: the plan whose A6 picker is open, and BA21: the plan whose batches are shown, each in place of the list.
  const [picking, setPicking] = useState<string | null>(null)
  const pickingEntry = picking === null ? null : (plans ?? []).find((entry) => entry.plan?.id === picking) ?? null
  const [showingBatches, setShowingBatches] = useState<string | null>(null)
  const elsewhere = reviewing !== null || picking !== null || showingBatches !== null
  // Its plan left the list (archived, deleted): the form closes, and never reopens on its own (R18).
  if (answering !== null && plans !== null && answeringEntry === null) setAnswering(null)
  // A plan whose state has been read is shown from it, never twice.
  const listedIds = new Set((plans ?? []).map((entry) => entry.plan?.id))
  const fresh = startingPlans.filter((plan) => !listedIds.has(plan.id))
  const any = (plans !== null && plans.length > 0) || fresh.length > 0
  const planner: PlannerLinks = { live: liveTerminals, readAt: liveReadAt, ended: endedPlanners, note: plannerNote, open: onOpenPlanner, answer: setAnswering, review: setReviewing, pick: setPicking, batches: setShowingBatches, changed: onChanged, connected, setConnected, factory: { open: onOpenFactory, busy: factoryBusy } }
  // Folders of the plans already listed, so the start form can offer them. Read outside the cards' boundary, so read
  // with care: nothing here may stop New plan or the form from showing.
  const folders = [...new Set([...(plans ?? []).flatMap((entry) => (entry.plan?.repository?.path ? [entry.plan.repository.path] : [])), ...recentProjects])]
  const started = () => {
    setStarting(false)
    onChanged()
  }

  return (
    <main ref={list} className="mx-auto flex w-full max-w-[1180px] flex-col gap-6 px-8 pb-10 pt-8">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2 tabIndex={-1} className="m-0 mb-1.5 text-[26px] font-bold">Plans</h2>
          <p className="m-0 text-muted">Each plan follows the standard workflow: planning steps, then build.</p>
        </div>
        {/* Not signed in: nothing can be started either, as nothing can be read. */}
        {!starting && failure?.kind !== 'notSignedIn' && (any || failure !== null) && (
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

      {starting && <StartPlan folderExample={folderExample} folders={folders} onStarted={started} onCancel={() => setStarting(false)} />}

      {plans === null && !failure && <p className="m-0 text-muted">Loading plans…</p>}

      {plans !== null && !any && !starting && !elsewhere && (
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
      {answering !== null && answeringPlan && (
        // Inside the boundary too: a plan of unexpected shape breaks only the form, never the tab (R11).
        <PlanBoundary resetKey={answeringPlan} onBack={() => setAnswering(null)}>
          <AnswerForm plan={answeringPlan} sent={answeringEntry?.sent ?? []} onClose={() => { focusId.current = answering; setAnswering(null) }}
            onSent={receipt => { saved(answering, receipt); focusId.current = answering; setAnswering(null) }} />
        </PlanBoundary>
      )}

      {reviewing !== null && (
        // Inside the boundary too: a review of unexpected shape breaks only this view, never the tab (APU2, R11).
        <PlanBoundary resetKey={reviewing} onBack={() => setReviewing(null)}>
          <ApprovalReview entry={reviewingEntry} ended={!!reviewingEntry?.plannerTerminal && plannerGone(reviewingEntry.plannerTerminal, planner, reviewingEntry.startedAt)} approval={reviewing.approval} outputId={reviewing.output}
            onClose={() => { focusId.current = reviewing.planId; setReviewing(null) }} onSent={receipt => saved(reviewing.planId, receipt)} />
        </PlanBoundary>
      )}

      {picking !== null && (
        // Inside the boundary too: a board of unexpected shape breaks only the picker, never the tab (R11).
        <PlanBoundary resetKey={picking} onBack={() => setPicking(null)}>
          <BatchPicker entry={pickingEntry} planId={picking} onClose={() => { focusId.current = picking; setPicking(null) }} />
        </PlanBoundary>
      )}

      {showingBatches !== null && (
        <PlanBoundary resetKey={showingBatches} onBack={() => setShowingBatches(null)}>
          <BatchView planId={showingBatches} onClose={() => { focusId.current = showingBatches; setShowingBatches(null) }} />
        </PlanBoundary>
      )}

      {plans !== null && any && answeringPlan === null && !elsewhere && (
        <PlanBoundary resetKey={plans}>
          <PlanCards dates={currentDates} receipts={receipts} plans={visible} starting={fresh} planner={planner} />
        </PlanBoundary>
      )}

      {archived.length > 0 && answeringPlan === null && !elsewhere && <Archived plans={archived} onChanged={onChanged} />}
    </main>
  )
}

/** What a card needs to lead to its planner: the terminals running (null: not read yet) and how to open one. */
interface PlannerLinks {
  live: string[] | null
  readAt: number | null
  ended: ReadonlyMap<string, number>
  note: { terminal: string; text: string } | null
  open: (terminal: string, startedAt?: string) => void
  /** Opens the answer form for this plan (#173). */
  answer: (planId: string) => void
  /** Opens the stack review of the approval a plan waits for (APU1). */
  review: (opened: { planId: string; approval: string; output: string }) => void
  /** BA1: opens the A6 picker of a plan. */
  pick: (planId: string) => void
  /** BA21: shows the batches of a plan. */
  batches: (planId: string) => void
  /** Reads the plans again after a change. */
  changed: () => void
  /** The plan whose planner was just connected, to which terminal, and how to set or clear it (CP15). */
  connected: { planId: string; terminal: string } | null
  setConnected: (connected: { planId: string; terminal: string } | null) => void
  /** Open in Factory (OIF): opens a repository's board, and whether the board is busy (OIF6). */
  factory: { open: (repository: string) => void; busy: boolean }
}

function PlanCards({ plans, starting, planner, receipts, dates }: {
  plans: PlanEntry[]; starting: StartingPlan[]; planner: PlannerLinks; receipts: Map<string, Receipt>; dates: Map<string, string>
}) {
  const rows = plans.map(entry => {
    const receipt = receipts.get(entry.plan.id)
    const current = receipt && pending(entry, receipt) ? receipt : undefined
    return {
      id: entry.plan.id,
      at: dates.get(entry.plan.id),
      card: <PlanCard plan={summarise(entry)} planner={planner} receipt={current} />,
    }
  })
  for (const plan of starting) rows.push({ id: plan.id, at: plan.startedAt, card: <StartingCard plan={plan} planner={planner} /> })
  const now = new Date().getTime()
  const time = (at?: string) => {
    const date = Date.parse(at ?? '')
    return validDate(at, now) ? date : -Infinity
  }
  rows.sort((a,b) => time(b.at) - time(a.at) || a.id.localeCompare(b.id, 'en'))
  return (
    <ul aria-label="Plans" className="m-0 flex list-none gap-3 flex-col p-0">
      {rows.map(row => <li key={row.id}>{row.card}</li>)}
    </ul>
  )
}

/** A plan just started: shown at once, until its planner writes plan.json (#197, B2). */
function StartingCard({ plan, planner }: { plan: StartingPlan; planner: PlannerLinks }) {
  const ended = plannerGone(plan.terminal, planner, plan.startedAt)
  const folder = plan.repository.path.split('/').filter(Boolean).pop() ?? plan.repository.path
  return (
    <article className="grid grid-cols-1 items-center gap-4 rounded-xl border border-line bg-surface px-5 py-[18px] md:grid-cols-[minmax(0,2fr)_minmax(0,3fr)_minmax(0,1fr)] md:gap-5">
      <div className="min-w-0">
        <p className="m-0 line-clamp-2 break-words text-[15px] font-semibold">{plan.idea}</p>
        <p className="m-0 mt-1 flex flex-wrap gap-x-2 font-mono text-xs text-muted [&>span+span]:before:mr-2 [&>span+span]:before:content-['·']">
          <span>{plan.repository.name ?? folder}</span>
          {plan.repository.isNew && <span>new project</span>}
          <span className="truncate">{plan.repository.path}</span>
        </p>
      </div>
      <p className="m-0 text-[13px] text-muted">{ended ? 'Startup stopped.' : 'Its planner is reading your idea.'}</p>
      <div className="flex flex-col items-start gap-1 md:items-end md:text-right">
        {!ended && <Activity label="Starting" startedAt={plan.startedAt} />}
        <PlannerLink terminal={plan.terminal} planner={planner} startedAt={plan.startedAt} />
      </div>
      <KeepActions planId={plan.id} archived={false} onChanged={planner.changed} />
    </article>
  )
}

/** "Open its planner in Sessions", or that it has ended: never a link to a terminal that is gone (#197, B4). */
function PlannerLink({ terminal, planner, primary = false, startedAt }: { terminal: string | null; planner: PlannerLinks; primary?: boolean; startedAt?: string }) {
  if (terminal === null) return null
  if (plannerGone(terminal, planner, startedAt)) return <span className="text-xs text-muted">Its planner has ended.</span>
  return (
    <>
    <button type="button" data-main-action onClick={() => planner.open(terminal, startedAt)}
      className={`whitespace-nowrap rounded-lg px-3 py-1.5 text-[13px] ${primary ? 'bg-accent font-semibold text-bg' : 'border border-line text-text'}`}>
      Open its planner in Sessions
    </button>
    {planner.note?.terminal === terminal && <span role="status" className="text-xs text-attn">{planner.note.text}</span>}
    </>
  )
}

/**
 * Connect its planner (CP1–CP15): Simon picks which running agent is this plan's planner. The one plan.json names comes
 * first, marked, but is never chosen for Simon: the agent wrote that file.
 */
function ConnectPlanner({ plan, planner }: { plan: PlanSummary; planner: PlannerLinks }) {
  const [open, setOpen] = useState(false)
  const [terminals, setTerminals] = useState<OwnedTerminal[] | null | 'failed'>(null)
  const [chosen, setChosen] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const group = useRef<HTMLDivElement>(null)
  const busy = useRef(false)
  const refocus = useRef(false)
  // A terminal Sessions no longer lists has ended: dropped, and the choice cleared (CP15).
  const shown = Array.isArray(terminals)
    ? [...terminals.filter((t) => t.id === plan.named), ...terminals.filter((t) => t.id !== plan.named)]
      .filter((t) => planner.live === null || planner.live.includes(t.id))
    : []
  if (chosen !== null && !shown.some((t) => t.id === chosen)) setChosen(null)
  const loaded = Array.isArray(terminals)

  useEffect(() => {
    if (open && loaded) group.current?.querySelector<HTMLInputElement>('input[type="radio"]')?.focus()
    if (!open && refocus.current) {
      refocus.current = false
      toggle.current?.focus() // Back to Connect its planner once it shows again (CP15).
    }
  }, [open, loaded])

  const show = async () => {
    setOpen(true)
    setTerminals(null)
    setChosen(null)
    setError(null)
    setTerminals((await readTerminals()) ?? 'failed')
  }
  const close = () => {
    if (busy.current) return
    refocus.current = true
    setOpen(false)
  }
  const connect = async () => {
    if (chosen === null || busy.current) return
    busy.current = true
    setSending(true)
    setError(null)
    const done = await connectPlanner(plan.id, chosen)
    busy.current = false
    setSending(false)
    if ('error' in done) {
      setError(done.error)
      return
    }
    setOpen(false)
    planner.setConnected({ planId: plan.id, terminal: chosen })
    planner.changed()
  }

  return (
    <div className="flex flex-col items-start gap-2 md:col-span-3">
      {!open && (
        <button ref={toggle} type="button" onClick={show} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">
          Connect its planner
        </button>
      )}
      {open && (
        <div className="flex w-full flex-col gap-2 rounded-lg border border-line p-3"
          onKeyDown={(event) => { if (event.key === 'Escape') { event.preventDefault(); close() } }}>
          <p className="m-0 text-[13px] text-muted">Switchboard does not know which terminal runs this plan&apos;s planner. Pick it once.</p>
          {terminals === 'failed' && <p className="m-0 text-[13px] text-attn">Switchboard could not read its terminals. Try again.</p>}
          {terminals === null && <p className="m-0 text-[13px] text-muted">Reading the running agents…</p>}
          {loaded && (
            <div ref={group} role="radiogroup" aria-label="Which terminal is this plan's planner?" className="flex flex-col gap-1">
              {shown.length === 0 && <p className="m-0 text-[13px] text-muted">No agent is running in Switchboard.</p>}
              {shown.map((t) => (
                <label key={t.id} className="flex items-center gap-2 text-[13px]">
                  <input type="radio" name={`planner-${plan.id}`} value={t.id} disabled={sending} checked={chosen === t.id} onChange={() => setChosen(t.id)} />
                  {choiceLabel(t, t.id === plan.named)}
                </label>
              ))}
            </div>
          )}
          {error !== null && <p role="alert" className="m-0 text-[13px] text-attn">{error}</p>}
          <div className="flex gap-2">
            <button type="button" onClick={connect} disabled={chosen === null || sending || !loaded}
              className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg disabled:opacity-50">
              Connect
            </button>
            <button type="button" onClick={close} disabled={sending} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Cancel</button>
          </div>
        </div>
      )}
    </div>
  )
}

/** "Claude Code in plant-care, started Dec 17, 2026, 08:15", in local time (CP2, CP12); the one plan.json names is marked (CP3). */
function choiceLabel(terminal: OwnedTerminal, named: boolean): string {
  const agent = terminal.agent === 'codex' ? 'Codex' : 'Claude Code'
  const folder = terminal.projectDirectory.split('/').filter(Boolean).pop() ?? terminal.projectDirectory
  const at = planDate(terminal.startedAt)
  return `${agent} in ${folder}, started ${at}${named ? ' (The plan names this one)' : ''}`
}

/** The private start record precedes terminal launch: an early read may not list the terminal yet. */
export const StartGraceMs = 30_000

function failureText(failure: ReadFailure): string {
  if (failure.kind === 'notSignedIn') return 'Switchboard could not sign this page in: the Sessions tab says why.'
  if (failure.kind === 'signedOut') return 'Could not read the plans. If Switchboard restarted, use the tab it opened.'
  return failure.status === null ? 'Could not read the plans.' : refusalText(failure.status, 'read the plans')
}

function PlanCard({ plan, planner, receipt }: { plan: PlanSummary; planner: PlannerLinks; receipt?: Receipt }) {
  const waiting = plan.state.kind === 'waiting' && (plan.offered || !plan.state.here)
  const card = useRef<HTMLElement>(null)
  // CP1: offered with no recorded planner, or one Sessions no longer lists; never while it runs or before it is known.
  const recordedRuns = plan.planner !== null && !plannerGone(plan.planner, planner, plan.startedAt)
  const offerConnect = plan.state.kind !== 'paused' && plan.state.kind !== 'unreadable' && !recordedRuns // CP1; a finished plan too (CF3)
  // CP15: after a connect, the card's main action takes focus once, on the first read that shows its recorded planner
  // (a read begun before the connect may still show none); never on a later read.
  useEffect(() => {
    // The read must show the terminal Simon chose: on a reconnect the card first still shows the old one (CP15).
    if (planner.connected?.planId !== plan.id || plan.planner !== planner.connected.terminal) return
    card.current?.querySelector<HTMLElement>('[data-main-action]')?.focus()
    planner.setConnected(null)
  })
  return (
    <article ref={card} tabIndex={-1} data-plan-id={plan.id} className={`grid grid-cols-1 items-center gap-4 rounded-xl border bg-surface px-5 py-[18px] md:grid-cols-[minmax(0,2fr)_minmax(0,3fr)_minmax(0,1fr)] md:gap-5 ${waiting ? 'border-attn' : 'border-line'}`}>
      <div className="min-w-0">
        {/* Written by an agent, so shown as text only (PSEC-05). */}
        <p className="m-0 line-clamp-2 break-words text-[15px] font-semibold">{plan.idea}</p>
        <p className="m-0 mt-1 flex flex-wrap gap-x-2 font-mono text-xs text-muted [&>span+span]:before:mr-2 [&>span+span]:before:content-['·']">
          <span>{plan.repository.label}</span>
          {plan.repository.isNew && <span>new project</span>}
          {plan.repository.path && <span className="truncate">{plan.repository.path}</span>}
        </p>
        {plan.unreadable && <p className="m-0 mt-1 text-[13px] text-attn">This plan&apos;s file could not be read</p>}
        {plan.batch !== null && <p className="m-0 mt-1 text-[13px]">{batchLine(plan.batch)}</p>}
      </div>
      <div className="min-w-0">
        <StepBar steps={plan.steps} waiting={waiting} />
        <p className="m-0 mt-2 text-[13px] text-muted">{plan.current ? stepTitle(plan.current) : plan.state.kind === 'paused' ? (plan.state.backlogComplete ? 'S9 · Backlog' : plan.state.setupComplete ? 'S8 · Repository setup' : plan.state.approvedDecisions ? 'S7 · Decisions' : 'S6 · PRD') : 'All steps done'}</p>
        {plan.state.kind !== 'paused' && plan.nextApproval && <p className="m-0 mt-1 text-xs text-muted">Next approval {plan.nextApproval.id}: {plan.nextApproval.what}</p>}
        {receipt && <div className="mt-3">
          {(receipt.kind === 'approve' || receipt.kind === 'requestChanges') && <strong>{decisionTitle(receipt.kind, receipt.targets[0], receipt.backlog)}</strong>}
          <Delivery receipt={receipt} remaining={plan.offered} ended={!!plan.planner && !recordedRuns} />
        </div>}
      </div>
      <PlanBadge receipt={receipt} plan={plan} planner={planner} />
      {offerConnect && <ConnectPlanner plan={plan} planner={planner} />}
      {plan.batch !== null && <button type="button" onClick={() => planner.batches(plan.id)}
        className="justify-self-start rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Show batches</button>}
      {plan.inFactory && plan.repository.name !== null && <OpenInFactory repository={plan.repository.name} factory={planner.factory} />}
      <KeepActions planId={plan.id} archived={false} onChanged={planner.changed} plannerKnown={plan.planner !== null} />
    </article>
  )
}

/**
 * Open in Factory (OIF2 to OIF10): the plan's issues are on GitHub, so its board is one press away. It reads the board
 * and nothing else; while the board reads or starts, it is unavailable and says why (OIF6).
 */
function OpenInFactory({ repository, factory }: { repository: string; factory: PlannerLinks['factory'] }) {
  const why = useId()
  return (
    <div className="flex flex-col items-start gap-1">
      <button type="button" aria-disabled={factory.busy || undefined} aria-describedby={factory.busy ? why : undefined}
        onClick={() => { if (!factory.busy) factory.open(repository) }}
        className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text aria-disabled:opacity-60">
        Open in Factory
      </button>
      {factory.busy && <p id={why} className="m-0 text-xs text-muted">The factory board is busy. Try again when it finishes.</p>}
    </div>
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

/** The plan's status, and what Simon does about it: every status has an action or says none is needed (#197, B3). */
function PlanBadge({ plan, planner, receipt }: { plan: PlanSummary; planner: PlannerLinks; receipt?: Receipt }) {
  const { state } = plan
  const terminal = plan.planner ?? null
  const pending = state.kind === 'waiting' && !plan.offered && plan.sent
  if ((state.kind === 'working' || (pending && !receipt)) && (!terminal || plannerGone(terminal, planner, plan.startedAt))) {
    return <span role="status" className="text-sm text-attn">
      {pending && (state.kind === 'waiting' && state.review ? 'Decision sent. ' : 'Saved. ')}
      {terminal ? 'Its planner has ended.' : 'The planner is unknown.'} Connect its planner to continue.
    </span>
  }
  if (state.kind === 'paused') return <p role="status" className="m-0 text-sm">{state.backlogComplete ? backlogComplete : state.setupComplete ? 'Repository setup complete. S8 is approved.' : state.approvedDecisions ? decisionsComplete : state.approvedPrd ? prdComplete : complete}</p>
  if (state.kind === 'waiting' && !plan.offered && plan.sent) {
    return <div className="flex flex-col items-start gap-1 md:items-end md:text-right">
      {!receipt && <span role="status">{plan.sent.text}</span>}
      <PlannerLink terminal={terminal} startedAt={plan.startedAt} planner={planner} primary />
    </div>
  }
  if (state.kind === 'waiting') {
    return (
      <div className="flex flex-col items-start gap-1 md:items-end md:text-right">
        <span className="whitespace-nowrap rounded-full bg-attn-tint px-3 py-1 text-[13px] font-semibold text-attn">{state.label}</span>
        {plan.sent && !receipt && <span className="text-xs text-muted">{plan.sent.text}</span>}
        {state.detail && <span className="text-xs text-muted">{state.detail}</span>}
        <span role="status" className="text-sm font-semibold text-text">{state.where}</span>
        {(state.review?.approval === 'A2' || state.review?.approval === 'A3' || state.review?.output === 'backlog') && plan.offered && <PlannerLink terminal={terminal} startedAt={plan.startedAt} planner={planner} />}
        {state.setupPr && <a className="rounded-lg bg-accent px-3 py-1.5 text-sm font-semibold text-bg"
          href={state.setupPr} target="_blank" rel="noopener noreferrer">Review setup PR on GitHub</a>}
        {state.here
          ? plan.offered ? (
            <button type="button" data-main-action className="whitespace-nowrap rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg"
              onClick={() => (state.review ? planner.review({ planId: plan.id, ...state.review }) : state.batch ? planner.pick(plan.id) : planner.answer(plan.id))}>
              {state.review ? `Review ${state.review.approval}` : state.batch ? 'Choose issues for A6' : state.label === 'Answer questions' ? 'Answer questions' : 'Say if they are done'}
            </button>
          ) : <PlannerLink terminal={terminal} startedAt={plan.startedAt} planner={planner} primary /> /* Everything sent: still leads to its planner (R16). */
          : <PlannerLink terminal={terminal} startedAt={plan.startedAt} planner={planner} primary />}
      </div>
    )
  }
  if (state.kind === 'unreadable') return <span className="text-[13px] font-semibold text-attn md:justify-self-end">Could not be read</span>
  const status = state.kind === 'building'
    ? <span className="whitespace-nowrap rounded-full bg-codex-tint px-3 py-1 text-[13px] font-semibold text-codex">Building</span>
    : state.kind === 'done'
      ? <span className="text-[13px] font-semibold text-ok">Done</span>
      : <Activity label="Planner working" />
  return (
    <div className="flex flex-col items-start gap-1 md:items-end md:text-right">
      {status}
      {state.kind === 'working' ? <>
        <span className="text-sm">Nothing to do now. The planner is working.</span>
        {Number.isFinite(Date.parse(plan.updatedAt)) && <span className="text-xs text-muted">
          Last updated <time dateTime={plan.updatedAt}>{planDate(plan.updatedAt)}</time>
        </span>}
      </> : <span className="text-xs text-muted">Nothing needed from you now.</span>}
      <PlannerLink terminal={terminal} startedAt={plan.startedAt} planner={planner} /> {/* A finished plan too, once connected (CF3). */}
    </div>
  )
}

/** Archive (or Restore) and Delete for one plan; Delete asks first, in place (K1–K4). */
/** `plannerKnown` false: Switchboard has no record of the plan's planner, so it cannot end it, and says so (CP18). */
function KeepActions({ planId, archived, onChanged, plannerKnown = true }: { planId: string; archived: boolean; onChanged: () => void; plannerKnown?: boolean }) {
  // Archive and Delete both end the planner, so both ask first (K3, R26); Restore does not.
  const [confirming, setConfirming] = useState<'Archive' | 'Delete' | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const base = archived ? `/api/plans/archived/${encodeURIComponent(planId)}` : `/api/plans/${encodeURIComponent(planId)}`
  const act = async (url: string, method: 'POST' | 'DELETE', what: string) => {
    setBusy(true)
    setError(null)
    const done = await changePlan(url, method, what)
    setBusy(false)
    setConfirming(null)
    if ('error' in done) setError(done.error)
    else {
      if (method === 'DELETE' || !archived) clearDraft(planId) // Archived or deleted: a later plan never inherits its draft (R20).
      onChanged()
    }
  }
  const button = 'rounded-lg border border-line px-3 py-1 text-xs text-muted hover:text-text disabled:opacity-50'
  return (
    <div className="col-span-full flex flex-wrap items-center gap-2 border-t border-line pt-3">
      {!confirming && (
        <>
          <button type="button" className={button} disabled={busy}
            onClick={() => (archived ? act(`${base}/restore`, 'POST', 'restore the plan') : setConfirming('Archive'))}>
            {archived ? 'Restore' : 'Archive'}
          </button>
          <button type="button" className={button} disabled={busy} onClick={() => setConfirming('Delete')}>Delete</button>
        </>
      )}
      {confirming && (
        <div role="group" aria-label={`${confirming} this plan?`} className="flex flex-wrap items-center gap-2">
          <span className="text-[13px] font-semibold">{confirming} this plan?</span>
          <span className="text-xs text-muted">
            {plannerKnown
              ? confirming === 'Delete'
                ? 'Its plan files are removed for good, and its planner is ended. The project folder is not touched.'
                : 'Its planner is ended. You can restore the plan later.'
              : `${confirming === 'Delete' ? 'Its plan files are removed for good. The project folder is not touched.' : 'You can restore the plan later.'} Switchboard doesn't know this plan's planner. End it yourself in Sessions first.`}
          </span>
          <button type="button" disabled={busy}
            onClick={() => (confirming === 'Delete' ? act(base, 'DELETE', 'delete the plan') : act(`${base}/archive`, 'POST', 'archive the plan'))}
            className="rounded-lg bg-attn px-3 py-1 text-xs font-semibold text-bg disabled:opacity-50">{confirming}</button>
          <button type="button" className={button} onClick={() => setConfirming(null)}>Cancel</button>
        </div>
      )}
      {error && <span role="alert" className="text-xs text-attn">{error}</span>}
    </div>
  )
}

/** The archived plans, folded below the list (K2). */
function Archived({ plans, onChanged }: { plans: ArchivedPlan[]; onChanged: () => void }) {
  const [open, setOpen] = useState(false)
  return (
    <section className="flex flex-col gap-3">
      <button type="button" aria-expanded={open} onClick={() => setOpen(!open)} className="self-start text-[13px] text-muted hover:text-text">
        Archived ({plans.length})
      </button>
      {open && (
        <ul aria-label="Archived plans" className="m-0 flex list-none flex-col gap-2 p-0">
          {plans.map((plan) => (
            <li key={plan.id}>
              <article className="grid grid-cols-1 gap-2 rounded-xl border border-line bg-surface px-5 py-3">
                <p className="m-0 line-clamp-2 break-words text-[14px]">{plan.idea}</p>
                <KeepActions planId={plan.id} archived onChanged={onChanged} plannerKnown={plan.plannerTerminal != null} />
              </article>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function plannerGone(terminal: string, planner: PlannerLinks, startedAt?: string) {
  // Not listed in a read made after it started: ended. Listed, not read yet, or started since: the link is offered,
  // and checked again when used (B4d–B4f).
  const startedSinceRead = startedAt !== undefined && planner.readAt !== null && Date.parse(startedAt) >= planner.readAt - StartGraceMs
  // A check that found it gone counts until a later read lists it again (B4g).
  const listed = planner.live !== null && planner.live.includes(terminal)
  const markedAt = planner.ended.get(terminal)
  const listedSinceMark = listed && markedAt !== undefined && planner.readAt !== null && planner.readAt > markedAt
  return markedAt !== undefined ? !listedSinceMark : planner.live !== null && !listed && !startedSinceRead
}

export function useReceipts() {
  return useState(() => new Map<string, Receipt>())
}

// Only presentation dates survive a reload. Never restore actions, answers or terminals.
function readDates(): Map<string, string> {
  try {
    const pairs: unknown = JSON.parse(localStorage.getItem('plan-start-dates') ?? '[]')
    if (Array.isArray(pairs)) return new Map(pairs.filter(pair => Array.isArray(pair)
      && typeof pair[0] === 'string' && validDate(pair[1], Date.now())))
  } catch { /* Missing or disabled storage. */ }
  return new Map()
}

function validDate(value: unknown, now: number) {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/.test(value)
    && Date.parse(value) <= now
}
