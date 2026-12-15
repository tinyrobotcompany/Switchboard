'use client'

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import type { OverviewSummary } from '../_overview/SessionOverview'
import { readPlans, type PlanEntry, type ReadFailure } from './api'
import { PlanList } from './PlanList'
import { countNeedingYou, needsYouText } from './progress'

// Plans are read again every few seconds while the page is open, so the count on the tab stays current from Sessions
// too (PUI-02). A live stream of plan changes, for the 1-second freshness target, comes with the backend (#168).
const PlanRefreshMs = 5000

type Tab = 'sessions' | 'plan'

/** What the Sessions tab's content is told, and how it reports back. */
export interface SessionsView {
  /** The Plan tab is shown: the sessions stay mounted, but their terminals must not be fitted to a hidden panel. */
  hidden: boolean
  onSummary: (summary: OverviewSummary) => void
  /** Shows the Sessions tab: a notification opened one of its terminals. */
  onShow: () => void
  /** Sign-in is over: the page holds the session cookie, so requests may go out, or it failed (the overview says why). */
  onSignedIn: (result: 'signed-in' | 'failed') => void
}

/**
 * Switchboard's two top-level tabs (PUI-01): Sessions, the default, and Plan. Sessions stays mounted while Plan is
 * shown, so its terminals stay connected; each tab shows how many items there need Simon (PUI-02).
 */
export function PlanTabs({ sessions }: { sessions: (view: SessionsView) => ReactNode }) {
  const [tab, setTab] = useState<Tab>('sessions')
  const [summary, setSummary] = useState<OverviewSummary>({ needsYou: 0, recentProjects: [] })
  const [signIn, setSignIn] = useState<'pending' | 'signed-in' | 'failed'>('pending')
  const { plans, failure: readFailure, refresh } = usePlans(signIn === 'signed-in')
  const failure: ReadFailure | null = signIn === 'failed' ? { kind: 'notSignedIn' } : readFailure
  const waiting = plans === null ? 0 : countNeedingYou(plans)
  const choose = (next: Tab) => {
    setTab(next)
    if (next === 'plan') refresh() // Fresh on arrival, whatever the poll.
  }
  const hidden = tab !== 'sessions'
  const view = useMemo<SessionsView>(
    () => ({ hidden, onSummary: setSummary, onShow: () => setTab('sessions'), onSignedIn: setSignIn }),
    [hidden],
  )

  return (
    <div className="flex h-dvh flex-col">
      <div role="tablist" aria-label="Switchboard" className="flex shrink-0 gap-1 border-b border-line bg-surface px-6 pt-1.5">
        <TabButton id="sessions" current={tab} onChoose={choose} count={summary.needsYou}>Sessions</TabButton>
        <TabButton id="plan" current={tab} onChoose={choose} count={waiting}>Plan</TabButton>
      </div>

      {/* The overview sizes itself to the window; here it fills what the tab row leaves. */}
      <div role="tabpanel" id="tabpanel-sessions" aria-labelledby="tab-sessions" hidden={hidden} className="min-h-0 flex-1 [&>div]:h-full">
        {sessions(view)}
      </div>
      {/* Kept mounted too, so a half-typed start form survives a look at Sessions. */}
      <div role="tabpanel" id="tabpanel-plan" aria-labelledby="tab-plan" hidden={tab !== 'plan'} className="relative min-h-0 flex-1 overflow-y-auto">
        <PlanList plans={plans} failure={failure} recentProjects={summary.recentProjects} onChanged={refresh} />
      </div>
    </div>
  )
}

function TabButton({ id, current, onChoose, count, children }: { id: Tab; current: Tab; onChoose: (tab: Tab) => void; count: number; children: ReactNode }) {
  const selected = id === current
  return (
    <button type="button" role="tab" id={`tab-${id}`} aria-selected={selected} aria-controls={selected ? `tabpanel-${id}` : undefined}
      onClick={() => onChoose(id)}
      className={`flex items-center gap-2 rounded-t-lg border-b-2 px-4 py-2 text-sm ${selected ? 'border-accent font-semibold text-text' : 'border-transparent text-muted hover:text-text'}`}>
      {children}
      {count > 0 && (
        <>
          <span className="sr-only">, {needsYouText(count)}</span>
          <span aria-hidden="true" className="rounded-full bg-attn-tint px-2 py-px text-xs font-semibold text-attn">{needsYouText(count)}</span>
        </>
      )}
    </button>
  )
}

/**
 * The plans as last read, why the latest read failed (or null), and a way to read them again now. Nothing is read
 * before sign-in, whose cookie every request needs. The refresh waits for each answer before the next read, so a slow
 * server is never overtaken; of answers that overlap, an older one never replaces a newer one.
 */
function usePlans(signedIn: boolean) {
  const [plans, setPlans] = useState<PlanEntry[] | null>(null)
  const [failure, setFailure] = useState<ReadFailure | null>(null)
  const mounted = useRef(true)
  const inFlight = useRef<Promise<void> | null>(null)
  const again = useRef(false)
  const refresh = useCallback((): Promise<void> => {
    if (!signedIn) return Promise.resolve()
    // One read at a time: a refresh asked for during a read runs once, right after it.
    if (inFlight.current) {
      again.current = true
      return inFlight.current
    }
    const read = (async () => {
      do {
        again.current = false
        const result = await readPlans()
        if (!mounted.current) return // An answer after the page closed changes nothing.
        // A failed read keeps the last good list on screen and says so.
        if ('failure' in result) setFailure(result.failure)
        else {
          setFailure(null)
          setPlans(result.plans)
        }
      } while (again.current)
    })().finally(() => {
      inFlight.current = null
    })
    inFlight.current = read
    return read
  }, [signedIn])

  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
    }
  }, [])

  useEffect(() => {
    if (!signedIn) return
    let running = true
    let timer: ReturnType<typeof setTimeout> | undefined
    const tick = () => refresh().then(() => {
      if (running) timer = setTimeout(tick, PlanRefreshMs)
    })
    tick()
    return () => {
      running = false
      clearTimeout(timer)
    }
  }, [signedIn, refresh])

  return { plans, failure, refresh }
}
