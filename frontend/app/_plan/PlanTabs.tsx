'use client'

import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from 'react'
import type { OverviewSummary } from '../_overview/SessionOverview'
import { readTerminals } from '../_overview/terminals'
import { readPlans, type PlanEntry, type ReadFailure, type StartingPlan, type ArchivedPlan } from './api'
import { withReceipts } from './Activity'
import { PlanList, StartGraceMs, useReceipts } from './PlanList'
import { countNeedingYou, needsYouText } from './progress'
import { onMac } from '../_terminal/appearance'
import { FactoryBoard, type BoardRequest } from '../_factory/FactoryBoard'
import { modifiersHeld, shortcutKeys, tabShortcut, type TabKey } from './shortcuts'

// Plans are read again every few seconds while the page is open, so the count on the tab stays current from Sessions
// too (PUI-02). A live stream of plan changes, for the 1-second freshness target, comes with the backend (#168).
export const PlanRefreshMs = 5000

type Tab = TabKey

/** What the Sessions tab's content is told, and how it reports back. */
export interface SessionsView {
  /** The Plan tab is shown: the sessions stay mounted, but their terminals must not be fitted to a hidden panel. */
  hidden: boolean
  onSummary: (summary: OverviewSummary) => void
  /** Shows the Sessions tab: a notification opened one of its terminals. */
  onShow: () => void
  /** Sign-in is over: the page holds the session cookie, so requests may go out, or it failed (the overview says why). */
  onSignedIn: (result: 'signed-in' | 'failed') => void
  /** The terminals the plans run their planners in, so Sessions can mark them (#170). */
  planners: ReadonlySet<string>
  /** A planner the Plan tab asked to open (#197): a new request each time, even for the same terminal. */
  opening: { terminal: string; seq: number } | null
}

/**
 * Switchboard's top-level tabs (PUI-01, FB1): Sessions, the default, Plan and Factory. Sessions stays mounted while Plan is
 * shown, so its terminals stay connected; each tab shows how many items there need Simon (PUI-02).
 */
export function PlanTabs({ sessions }: { sessions: (view: SessionsView) => ReactNode }) {
  const [tab, setTab] = useState<Tab>('sessions')
  const [summary, setSummary] = useState<OverviewSummary>({ needsYou: 0, recentProjects: [], terminals: null })
  const [signIn, setSignIn] = useState<'pending' | 'signed-in' | 'failed'>('pending')
  const { plans, folderExample, starting, archived, failure: readFailure, refresh } = usePlans(signIn === 'signed-in')
  const [opening, setOpening] = useState<{ terminal: string; seq: number } | null>(null)
  // Planners a fresh check found gone, with when that check began.
  const [ended, setEnded] = useState<ReadonlyMap<string, number>>(new Map())
  const [note, setNote] = useState<{ terminal: string; text: string } | null>(null)
  // "Open its planner in Sessions" (#197, B4f): checked against a fresh terminal list first. Sessions shows with that
  // planner's terminal selected only if it is listed; one not listed has ended, and nothing opens.
  // A planner not listed while still starting (B4g) is not marked ended: its terminal may be starting yet.
  // Sessions, shown with this terminal selected: the one way both a planner's Open and the Factory's Open in Sessions
  // (FR15) get there, each after checking the terminal is listed.
  const showInSessions = useCallback((terminal: string) => {
    setOpening((current) => ({ terminal, seq: (current?.seq ?? 0) + 1 }))
    setTab('sessions')
  }, [])
  const openPlanner = useCallback(async (terminal: string, startedAt?: string) => {
    const checkedAt = Date.now()
    const list = await readTerminals()
    if (list === null) {
      setNote({ terminal, text: 'Could not check its planner. Try again.' })
      return
    }
    setNote(null)
    if (!list.some((t) => t.id === terminal)) {
      if (startedAt !== undefined && Date.now() - Date.parse(startedAt) < StartGraceMs) {
        setNote({ terminal, text: 'Its planner is still starting. Try again in a moment.' })
      } else {
        setEnded((current) => new Map([...current, [terminal, checkedAt]]))
      }
      return
    }
    showInSessions(terminal)
  }, [showInSessions])
  // Open in Factory (OIF3): the Factory tab, asked to read a plan's repository; a new request each press (OIF8).
  const [factoryRequest, setFactoryRequest] = useState<BoardRequest | null>(null)
  const [factoryBusy, setFactoryBusy] = useState(false)
  const presses = useRef(0)
  const openFactory = useCallback((repository: string) => {
    if (factoryBusy || signIn !== 'signed-in') return // OIF6; OIF12: no board to read it
    presses.current += 1
    setFactoryRequest({ repository, seq: presses.current })
    setTab('factory')
  }, [factoryBusy, signIn])
  // OIF11: once the board took a press, it is gone, so a board that starts afresh never reads it.
  const factoryTaken = useCallback((seq: number) => setFactoryRequest((current) => (current?.seq === seq ? null : current)), [])
  // OIF12: a press waiting for a board that went with the sign-in is dropped.
  const signedIn = useCallback((result: 'signed-in' | 'failed') => {
    setSignIn(result)
    if (result !== 'signed-in') setFactoryRequest(null)
  }, [])
  const failure: ReadFailure | null = signIn === 'failed' ? { kind: 'notSignedIn' } : readFailure
  const receiptState = useReceipts()
  const waiting = plans === null ? 0 : countNeedingYou(withReceipts(plans, receiptState[0]))
  const choose = useCallback((next: Tab) => {
    setTab(next)
    if (next === 'plan') refresh() // Fresh on arrival, whatever the poll.
  }, [refresh])
  const { mac, armed } = useTabShortcuts(choose)
  const hidden = tab !== 'sessions'
  // Keyed by the ids, so a read that changes no planner does not redraw Sessions.
  // The recorded planners (CP5), never the terminal a plan file names; starting plans' terminals are Switchboard's own.
  const plannerKey = [...(plans ?? []).flatMap((entry) => entry.plannerTerminal ?? []), ...starting.map((plan) => plan.terminal)].sort().join('\n')
  const view = useMemo<SessionsView>(
    () => ({
      hidden, onSummary: setSummary, onShow: () => setTab('sessions'), onSignedIn: signedIn,
      planners: new Set(plannerKey === '' ? [] : plannerKey.split('\n')), opening,
    }),
    [hidden, plannerKey, opening, signedIn],
  )

  return (
    <div className="flex h-dvh flex-col">
      <div role="tablist" aria-label="Switchboard" className="flex shrink-0 gap-1 border-b border-line bg-surface px-6 pt-1.5">
        <TabButton id="sessions" current={tab} onChoose={choose} count={summary.needsYou} mac={mac} armed={armed}>Sessions</TabButton>
        <TabButton id="plan" current={tab} onChoose={choose} count={waiting} mac={mac} armed={armed}>Plan</TabButton>
        <TabButton id="factory" current={tab} onChoose={choose} count={0} mac={mac} armed={armed}>Factory</TabButton>
      </div>

      {/* The overview sizes itself to the window; here it fills what the tab row leaves. */}
      <div role="tabpanel" id="tabpanel-sessions" aria-labelledby="tab-sessions" hidden={hidden} className="min-h-0 flex-1 [&>div]:h-full">
        {sessions(view)}
      </div>
      {/* Kept mounted too, so a half-typed start form survives a look at Sessions. */}
      <div role="tabpanel" id="tabpanel-plan" aria-labelledby="tab-plan" hidden={tab !== 'plan'} className="relative min-h-0 flex-1 overflow-y-auto">
        <PlanList plans={plans} folderExample={folderExample} receiptState={receiptState} starting={tab === 'plan' ? starting : []} archived={archived} failure={failure} recentProjects={summary.recentProjects} onChanged={refresh}
          liveTerminals={summary.terminals ?? null} liveReadAt={summary.terminalsReadAt ?? null} endedPlanners={ended}
          plannerNote={note} onOpenPlanner={openPlanner} onOpenFactory={openFactory} factoryBusy={factoryBusy} />
      </div>
      {/* The factory board (FB1): kept mounted, so a board read stays while Sessions or Plan is shown. */}
      <div role="tabpanel" id="tabpanel-factory" aria-labelledby="tab-factory" hidden={tab !== 'factory'} className="min-h-0 flex-1 overflow-y-auto">
        <FactoryBoard signedIn={signIn === 'signed-in'} shown={tab === 'factory'} onOpenRun={showInSessions}
          request={factoryRequest} onBusy={setFactoryBusy} onTaken={factoryTaken} />
      </div>
    </div>
  )
}

function TabButton({ id, current, onChoose, count, mac, armed, children }: {
  id: Tab; current: Tab; onChoose: (tab: Tab) => void; count: number; mac: boolean; armed: boolean; children: ReactNode
}) {
  const selected = id === current
  const keys = shortcutKeys(id, mac)
  return (
    <button type="button" role="tab" id={`tab-${id}`} aria-selected={selected} aria-controls={selected ? `tabpanel-${id}` : undefined}
      aria-keyshortcuts={keys.aria} onClick={() => onChoose(id)}
      className={`flex items-center gap-2 rounded-t-lg border-b-2 px-4 py-2 text-sm ${selected ? 'border-accent font-semibold text-text' : 'border-transparent text-muted hover:text-text'}`}>
      {children}
      {/* The keys, as key caps that light up while the modifier is held, so the shortcut is learnt by seeing it. */}
      <span aria-hidden="true" data-armed={String(armed)}
        className={`flex items-center gap-0.5 transition-opacity motion-reduce:transition-none ${armed ? 'opacity-100' : 'opacity-60'}`}>
        {keys.caps.map((cap) => (
          <kbd key={cap}
            className={`min-w-[1.4em] rounded-[5px] border px-1 text-center font-sans text-[11px] leading-[1.6] shadow-[inset_0_-1px_0_var(--color-line)] transition-colors motion-reduce:transition-none ${
              armed ? 'border-accent bg-accent text-bg' : 'border-line bg-raised text-muted'}`}>
            {cap}
          </kbd>
        ))}
      </span>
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
 * The tab shortcuts (#170), from anywhere on the page: a capturing listener on the window sees the key before a
 * terminal or field does, and a key it handles goes no further. `armed` is true while the shortcut's modifiers are
 * held, so the key caps can light up; it ends when they are let go or the window loses focus.
 */
function useTabShortcuts(choose: (tab: Tab) => void) {
  // The platform never changes while the page is open; the page built ahead of time shows the Mac keys.
  const mac = useSyncExternalStore(noChanges, onMac, () => true)
  const [armed, setArmed] = useState(false)
  useEffect(() => {
    const isMac = mac
    const down = (event: KeyboardEvent) => {
      setArmed(modifiersHeld(event, isMac))
      const tab = tabShortcut(event, isMac)
      // A modal question is open: nothing behind it, the tabs included, takes a key (APU11).
      if (tab === null || document.querySelector('[aria-modal="true"]') !== null) return
      event.preventDefault()
      event.stopPropagation()
      choose(tab)
    }
    // Letting go of one of the shortcut's own modifiers dims the caps, whatever the event still reports held.
    const released = (event: KeyboardEvent) => event.key === 'Control' || (!isMac && event.key === 'Shift')
    const up = (event: KeyboardEvent) => setArmed(!released(event) && modifiersHeld(event, isMac))
    const away = () => setArmed(false)
    window.addEventListener('keydown', down, { capture: true })
    window.addEventListener('keyup', up, { capture: true })
    window.addEventListener('blur', away)
    return () => {
      window.removeEventListener('keydown', down, { capture: true })
      window.removeEventListener('keyup', up, { capture: true })
      window.removeEventListener('blur', away)
    }
  }, [choose, mac])
  return { mac, armed }
}

const noChanges = () => () => {}

/**
 * The plans as last read, why the latest read failed (or null), and a way to read them again now. Nothing is read
 * before sign-in, whose cookie every request needs. The refresh waits for each answer before the next read, so a slow
 * server is never overtaken; of answers that overlap, an older one never replaces a newer one.
 */
function usePlans(signedIn: boolean) {
  const [plans, setPlans] = useState<PlanEntry[] | null>(null)
  const [folderExample, setFolderExample] = useState<string>()
  const [starting, setStarting] = useState<StartingPlan[]>([])
  const [archived, setArchived] = useState<ArchivedPlan[]>([])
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
          setFolderExample(result.folderExample)
          setStarting(result.starting)
          setArchived(result.archived)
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

  return { plans, folderExample: signedIn && !failure ? folderExample : undefined, starting, archived, failure, refresh }
}
