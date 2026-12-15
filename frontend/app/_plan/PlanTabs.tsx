'use client'

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { readPlans, type PlanEntry } from './api'
import { PlanList } from './PlanList'
import { countNeedingYou, needsYouText } from './progress'

// Plans are read again every few seconds while the page is open, so the count on the tab stays current from Sessions
// too (PUI-02). A live stream of plan changes, for the 1-second freshness target, comes with the backend (#168).
const PlanRefreshMs = 5000

type Tab = 'sessions' | 'plan'

/**
 * Switchboard's two top-level tabs (PUI-01): Sessions, the default, and Plan. Sessions stays mounted while Plan is
 * shown, so its terminals stay connected.
 */
export function PlanTabs({ sessions }: { sessions: ReactNode }) {
  const [tab, setTab] = useState<Tab>('sessions')
  const { plans, failed, refresh } = usePlans()
  const waiting = plans === null ? 0 : countNeedingYou(plans)
  const choose = (next: Tab) => {
    setTab(next)
    if (next === 'plan') refresh() // Fresh on arrival, whatever the poll.
  }

  return (
    <div className="flex h-dvh flex-col">
      <div role="tablist" aria-label="Switchboard" className="flex shrink-0 gap-1 border-b border-line bg-surface px-6 pt-1.5">
        <TabButton id="sessions" current={tab} onChoose={choose}>Sessions</TabButton>
        <TabButton id="plan" current={tab} onChoose={choose}>
          Plan
          {waiting > 0 && (
            <>
              <span className="sr-only">, {needsYouText(waiting)}</span>
              <span aria-hidden="true" className="rounded-full bg-attn-tint px-2 py-px text-xs font-semibold text-attn">{needsYouText(waiting)}</span>
            </>
          )}
        </TabButton>
      </div>

      {/* The overview sizes itself to the window; here it fills what the tab row leaves. */}
      <div role="tabpanel" id="tabpanel-sessions" aria-labelledby="tab-sessions" hidden={tab !== 'sessions'} className="min-h-0 flex-1 [&>div]:h-full">
        {sessions}
      </div>
      {tab === 'plan' && (
        <div role="tabpanel" id="tabpanel-plan" aria-labelledby="tab-plan" className="relative min-h-0 flex-1 overflow-y-auto">
          <PlanList plans={plans} failed={failed} onChanged={refresh} />
        </div>
      )}
    </div>
  )
}

function TabButton({ id, current, onChoose, children }: { id: Tab; current: Tab; onChoose: (tab: Tab) => void; children: ReactNode }) {
  const selected = id === current
  return (
    <button type="button" role="tab" id={`tab-${id}`} aria-selected={selected} aria-controls={selected ? `tabpanel-${id}` : undefined}
      onClick={() => onChoose(id)}
      className={`flex items-center gap-2 rounded-t-lg border-b-2 px-4 py-2 text-sm ${selected ? 'border-accent font-semibold text-text' : 'border-transparent text-muted hover:text-text'}`}>
      {children}
    </button>
  )
}

/** The plans as last read, whether the latest read failed, and a way to read them again now. */
function usePlans() {
  const [plans, setPlans] = useState<PlanEntry[] | null>(null)
  const [failed, setFailed] = useState(false)
  const mounted = useRef(false)
  const refresh = useCallback(() => {
    readPlans().then((list) => {
      if (!mounted.current) return // An answer after the page closed changes nothing.
      // A failed read keeps the last good list on screen and says so.
      setFailed(list === null)
      if (list !== null) setPlans(list)
    })
  }, [])

  useEffect(() => {
    mounted.current = true
    refresh()
    const poll = setInterval(refresh, PlanRefreshMs)
    return () => {
      mounted.current = false
      clearInterval(poll)
    }
  }, [refresh])

  return { plans, failed, refresh }
}
