'use client'

import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import TerminalView from '../_terminal/TerminalView'
import { forgetTerminalAppearance, keepTerminalAppearances } from '../_terminal/appearance'
import AlertsMenu from './AlertsMenu'
import { useAttentionAlerts } from './alerts'
import { applyMessage, connect, signIn, type Sessions, type StreamStatus } from './live'
import { NeedsYouCard, SessionCard, type CardAction } from './Cards'
import { buildOverview, buildSidebar, type Card, type Overview as OverviewData } from './overview'
import { EndAgent } from './EndAgent'
import { NewAgent } from './NewAgent'
import { loadOlderPage, olderRemaining as readOlderRemaining } from './older'
import { BackgroundShells } from './BackgroundShells'
import { SessionDetails } from './SessionDetails'
import { AgentGraph } from './AgentGraph'
import { useSeen } from './seen'
import { SessionSidebar } from './SessionSidebar'
import { readTerminals, type OwnedTerminal } from './terminals'
import type { SessionSnapshot } from './types'
import { readUpdate, type Update } from './update'

export const TerminalRefreshMs = 5000
// The page asks the local server again every hour, so a long-open page learns of a release; GitHub is asked at most
// once a day by the server itself.
const UpdateRefreshMs = 60 * 60 * 1000

export type PageStatus = StreamStatus | 'signed-out' | 'unreachable' | 'cookie-blocked'

const statusText: Record<PageStatus, string> = {
  connecting: 'Connecting…',
  live: 'Live',
  reconnecting: 'Reconnecting…',
  restarted: 'Signed out',
  'signed-out': 'Signed out',
  unreachable: 'Not reachable',
  'cookie-blocked': 'Sign-in blocked',
}

/** The overview (PRD UI-01, UI-02), kept up to date from the session stream without reloading. */
/** What the tabs above the overview show of it: how many sessions need Simon, and the folders worked in recently. */
export interface OverviewSummary {
  needsYou: number
  recentProjects: string[]
  /** The terminals running now, or null when the latest read failed or none was made yet (#197: the Plan tab links to its planners). */
  terminals?: string[] | null
  /** When that read began (ms since the epoch), or null with it: a planner started after it is not known to have ended. */
  terminalsReadAt?: number | null
}

export default function SessionOverview({ hidden = false, onSummary, onShow, onSignedIn, planners, opening = null }: {
  /** Another tab is shown: terminals stay connected but are not fitted to a panel that is not laid out. */
  hidden?: boolean
  onSummary?: (summary: OverviewSummary) => void
  /** Asks the tabs above to show the overview again, when a notification opens one of its terminals. */
  onShow?: () => void
  /** Told once sign-in is over: signed in (other views may send requests with the cookie), or failed. */
  onSignedIn?: (result: 'signed-in' | 'failed') => void
  /** The terminals plans run their planners in (#170). */
  planners?: ReadonlySet<string>
  /** A terminal the Plan tab asked to open (#197); a new request each time, even for the same terminal. */
  opening?: { terminal: string; seq: number } | null
} = {}) {
  const [sessions, setSessions] = useState<Sessions>(new Map())
  // Sign-in runs once per page; it tells whoever is listening at the time it ends.
  const signedIn = useRef(onSignedIn)
  useEffect(() => {
    signedIn.current = onSignedIn
  }, [onSignedIn])
  const [status, setStatus] = useState<PageStatus>('connecting')
  const [now, setNow] = useState(() => new Date())
  const [terminals, setTerminals] = useState<OwnedTerminal[]>([])
  // When the latest successful read of the terminals began, or null when the latest read failed (#197, B4d).
  const [terminalsReadAt, setTerminalsReadAt] = useState<number | null>(null)
  // The terminals opened since the page loaded stay connected while another is shown. One terminal, or the details
  // of one session running elsewhere, is shown at a time; neither shows the overview.
  const [opened, setOpened] = useState<string[]>([])
  const [selected, setSelected] = useState<string | null>(null)
  // Split view: a second terminal on screen beside the selected one (Simon, 2026-12-12).
  const [beside, setBeside] = useState<string | null>(null)
  const [details, setDetails] = useState<string | null>(null)
  // A planner the Plan tab asked for opens as a terminal chosen here would (#197), adjusted while rendering, once per request.
  const [handled, setHandled] = useState(opening)
  if (opening !== handled) {
    setHandled(opening)
    if (opening !== null) {
      const id = opening.terminal
      setOpened((current) => (current.includes(id) ? current : [...current, id]))
      if (id === beside) setBeside(selected)
      setSelected(id)
      setDetails(null)
    }
  }
  const [olderRemaining, setOlderRemaining] = useState(0)
  const [loadingOlder, setLoadingOlder] = useState(false)
  const [update, setUpdate] = useState<Update | null>(null)
  const mounted = useRef(false)
  const refreshTerminals = useCallback(() => {
    const began = Date.now()
    readTerminals().then((list) => {
      if (!mounted.current) return // A refresh that answers after the page closed changes nothing.
      setTerminals(list ?? [])
      setTerminalsReadAt(list === null ? null : began)
      // An agent that ended while its terminal was not on this page takes its own appearance with it (Codex review
      // of #153); a list that could not be read forgets nothing.
      if (list !== null) keepTerminalAppearances(list.map((terminal) => terminal.id))
    })
  }, [])

  useEffect(() => {
    let close = () => {}
    mounted.current = true
    let terminalPoll: ReturnType<typeof setInterval> | undefined
    let updatePoll: ReturnType<typeof setInterval> | undefined
    let stopped = false
    signIn(window).then((result) => {
      if (stopped) return
      const failed = result === 'refused' || result === 'unreachable' || result === 'cookie-blocked'
      signedIn.current?.(failed ? 'failed' : 'signed-in')
      if (result === 'refused' || result === 'unreachable' || result === 'cookie-blocked') {
        setStatus(result === 'refused' ? 'signed-out' : result)
        return
      }

      close = connect(EventSource, (type, data) => setSessions((current) => applyMessage(current, type, data)), setStatus)
      // Terminals start and end while the page is open, so the list is read again every few seconds.
      refreshTerminals()
      terminalPoll = setInterval(refreshTerminals, TerminalRefreshMs)
      readOlderRemaining().then((count) => {
        if (mounted.current) setOlderRemaining(count)
      })
      const refreshUpdate = () => readUpdate().then((found) => {
        if (mounted.current) setUpdate(found)
      })
      refreshUpdate()
      updatePoll = setInterval(refreshUpdate, UpdateRefreshMs)
    })
    const clock = setInterval(() => setNow(new Date()), 1000) // Keeps the ages current.
    return () => {
      stopped = true
      mounted.current = false
      close()
      clearInterval(clock)
      clearInterval(terminalPoll)
      clearInterval(updatePoll)
    }
  }, [refreshTerminals])

  const open = useCallback((id: string | null) => {
    if (id !== null) setOpened((current) => (current.includes(id) ? current : [...current, id]))
    // The overview closes the split; choosing the terminal beside swaps the two.
    if (id === null) setBeside(null)
    else if (id === beside) setBeside(selected)
    setSelected(id)
    setDetails(null)
  }, [beside, selected])
  const openBeside = useCallback((id: string) => {
    setOpened((current) => (current.includes(id) ? current : [...current, id]))
    setBeside(id)
  }, [])
  // A page of older sessions: they arrive over the event stream; only the count left is kept here (issue #72).
  const loadOlder = useCallback(() => {
    setLoadingOlder(true)
    loadOlderPage().then((remaining) => {
      if (!mounted.current) return
      setLoadingOlder(false)
      if (remaining !== null) setOlderRemaining(remaining)
    })
  }, [])
  const showDetails = useCallback((id: string) => {
    setSelected(null)
    setBeside(null)
    setDetails(id)
  }, [])
  const started = useCallback((id: string) => {
    refreshTerminals()
    open(id)
  }, [refreshTerminals, open])
  const ended = useCallback((id: string) => {
    setOpened((current) => current.filter((other) => other !== id))
    forgetTerminalAppearance(id) // Its own appearance goes with it; a new terminal starts from the default.
    // When the main terminal ends, the one beside it takes the whole width.
    if (selected === id) {
      setSelected(beside)
      setBeside(null)
    } else if (beside === id) setBeside(null)
    refreshTerminals()
  }, [refreshTerminals, selected, beside])

  const overview = useMemo(() => buildOverview([...sessions.values()], now), [sessions, now])
  return (
    <OverviewView
      planners={planners}
      hidden={hidden}
      onSummary={onSummary}
      onShow={onShow}
      overview={overview}
      now={now}
      sessions={[...sessions.values()]}
      status={status}
      terminals={terminals}
      terminalsReadAt={terminalsReadAt}
      onTerminalsChanged={refreshTerminals}
      opened={opened}
      selected={selected}
      beside={beside}
      details={details}
      onOpen={open}
      onBeside={openBeside}
      onCloseBeside={() => setBeside(null)}
      onDetails={showDetails}
      olderRemaining={olderRemaining}
      update={update}
      loadingOlder={loadingOlder}
      onLoadOlder={loadOlder}
      onStarted={started}
      onEnded={ended}
    />
  )
}

export function OverviewView({
  overview, now = new Date(), sessions = [], status, terminals = [], terminalsReadAt = 0, onTerminalsChanged = () => {}, opened = [], selected = null, beside = null, details = null,
  onOpen = () => {}, onBeside, onCloseBeside = () => {}, onDetails = () => {}, onStarted = onOpen, onEnded = () => {}, olderRemaining = 0, loadingOlder = false,
  onLoadOlder = () => {}, update = null, hidden = false, onSummary, onShow = () => {}, planners,
}: {
  /** The terminals plans run their planners in (#170). */
  planners?: ReadonlySet<string>
  overview: OverviewData
  /** The time the overview was built for: a stopped agent counts as idle after an hour. */
  now?: Date
  /** The sessions as read, for the details of one. */
  sessions?: SessionSnapshot[]
  status: PageStatus
  terminals?: OwnedTerminal[]
  onTerminalsChanged?: () => void
  /** The terminals with a live view, shown one at a time beside the sidebar. */
  opened?: string[]
  /** The terminal shown, or null. */
  selected?: string | null
  /** The terminal shown beside the selected one in split view, or null. */
  beside?: string | null
  /** The session whose details are shown, or null. */
  details?: string | null
  onOpen?: (id: string | null) => void
  /** Opens a terminal beside the one on screen; without it, the sidebar offers no split. */
  onBeside?: (id: string) => void
  onCloseBeside?: () => void
  onDetails?: (id: string) => void
  onStarted?: (id: string) => void
  onEnded?: (id: string) => void
  /** How many sessions older than the server's start-up window are not loaded yet. */
  olderRemaining?: number
  loadingOlder?: boolean
  onLoadOlder?: () => void
  /** A newer release to offer, or null. */
  update?: Update | null
  /** Another tab is shown: its terminals stay connected, but none is fitted while the overview is not laid out. */
  hidden?: boolean
  /** Told how many sessions need Simon and which folders he worked in, whenever either changes. */
  onSummary?: (summary: OverviewSummary) => void
  /** Asks the tabs above to show the overview again. */
  onShow?: () => void
  /** When the latest successful read of `terminals` began, or null when the latest read failed (#197). */
  terminalsReadAt?: number | null
}) {
  // Folders Simon worked in recently: those of the sessions on screen, then those of the terminals.
  const recentProjects = [...new Set([...overview.groups.map((g) => g.path), ...terminals.map((t) => t.projectDirectory)])].filter(Boolean)
  const empty = overview.needsYou.length === 0 && overview.groups.length === 0
  const [seen, markSeen] = useSeen(terminals.flatMap((t) => (t.sessionId ? [t.sessionId] : [])))
  const sidebar = buildSidebar(overview, terminals, seen, now)
  // The tab title counts the agents waiting for Simon, and he is alerted as he chose (Simon, 2026-12-12). Behind
  // another tab nothing here is looked at, and a notification opening a terminal brings the overview back.
  useAttentionAlerts({
    items: sidebar.needsYou, selected, beside, shown: !hidden,
    onOpen: (terminalId) => {
      onShow()
      onOpen(terminalId)
    },
  })
  // The tabs above count as the window title does.
  const needsYouCount = sidebar.needsYou.length
  const recentKey = recentProjects.join('\n')
  const terminalKey = terminalsReadAt !== null ? terminals.map((t) => t.id).join('\n') : null
  useEffect(() => {
    onSummary?.({
      needsYou: needsYouCount, recentProjects: recentKey === '' ? [] : recentKey.split('\n'),
      terminals: terminalKey === null ? null : terminalKey === '' ? [] : terminalKey.split('\n'),
      terminalsReadAt,
    })
  }, [onSummary, needsYouCount, recentKey, terminalKey, terminalsReadAt])
  const waiting = new Set(sidebar.needsYou.map((item) => item.terminalId))
  // A session Switchboard runs opens its terminal (Simon's test of 2026-12-07, point 3); any other, its details.
  const terminalOf = new Map(terminals.flatMap((t) => (t.sessionId ? [[t.sessionId, t.id] as const] : [])))
  const action = (card: Card): CardAction => {
    const terminal = terminalOf.get(card.id)
    return terminal ? { label: 'Open terminal', run: () => onOpen(terminal) } : { label: 'Details', run: () => onDetails(card.id) }
  }
  const allCards = [...overview.needsYou, ...overview.groups.flatMap((g) => g.sessions), ...overview.earlier]
  // The session on screen has been seen up to its latest activity: its reply is read (Simon, 2026-12-10). Behind
  // another tab nothing is on screen.
  const onScreen = hidden ? null : selected !== null ? terminals.find((t) => t.id === selected)?.sessionId ?? null : details
  const onScreenAt = onScreen === null ? 0 : allCards.find((c) => c.id === onScreen)?.lastActivityAt ?? 0
  useEffect(() => {
    if (onScreen !== null && onScreenAt > 0) markSeen(onScreen, onScreenAt)
  }, [onScreen, onScreenAt, markSeen])
  const shownSession = details === null ? undefined : sessions.find((s) => s.id === details)
  const shownCard = details === null ? undefined : allCards.find((c) => c.id === details)
  // A terminal whose session is known can also show that session's details, while staying connected (Simon's test of
  // 2026-12-08: "once in the terminal screen, I don't see how to come back to this screen").
  // The tab shown in one terminal's pane other than its terminal: its details or background shells.
  const [paneTab, setPaneTab] = useState<{ terminal: string; tab: 'details' | 'shells' } | null>(null)
  const sessionOf = (terminalId: string) => {
    const sessionId = terminals.find((t) => t.id === terminalId)?.sessionId
    const session = sessionId ? sessions.find((s) => s.id === sessionId) : undefined
    const card = sessionId ? allCards.find((c) => c.id === sessionId) : undefined
    return session && card ? { session, card } : null
  }
  return (
    <div className="flex h-dvh flex-col">
      <header className="flex flex-wrap items-center gap-4 border-b border-line bg-surface px-8 py-3.5">
        <div className="flex items-center gap-2.5">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" className="text-accent" aria-hidden="true">
            <circle cx="5" cy="6" r="2" /><circle cx="5" cy="18" r="2" /><circle cx="19" cy="12" r="2" /><path d="M7 6h4l4 6M7 18h4l4-6" />
          </svg>
          <h1 className="m-0 text-[17px] font-bold tracking-tight">Switchboard</h1>
        </div>
        <div className="flex-auto" />
        {update && (
          <p role="status" aria-label="Update available" className="m-0 flex flex-wrap items-center gap-x-2 text-[13px] text-muted">
            {update.installCommand ? (
              <span>
                Switchboard {update.latest} is available: install it with{' '}
                <code className="rounded bg-raised px-1.5 py-0.5 text-text">{update.installCommand}</code>, then stop Switchboard
                with Ctrl+C and run <code className="rounded bg-raised px-1.5 py-0.5 text-text">switchboard</code> again.
              </span>
            ) : (
              <span>
                Switchboard {update.latest} is available: stop Switchboard with Ctrl+C and run{' '}
                <code className="rounded bg-raised px-1.5 py-0.5 text-text">switchboard</code> to install it.
              </span>
            )}
            <a href={update.releaseUrl} target="_blank" rel="noreferrer" className="text-accent underline-offset-2 hover:underline">
              Release notes
            </a>
          </p>
        )}
        {status !== 'signed-out' && status !== 'restarted' && status !== 'unreachable' && status !== 'cookie-blocked' && (
          <>
            <AlertsMenu />
            <NewAgent recentProjects={recentProjects} onStarted={onStarted} />
          </>
        )}
        <span className="flex items-center gap-1.5 text-[13px] text-muted">
          <span className={`size-2 rounded-full ${status === 'live' ? 'bg-ok' : 'bg-attn'}`} aria-hidden="true" />
          {statusText[status]}
        </span>
      </header>

      <div className="flex min-h-0 flex-1">
        <SessionSidebar
          sidebar={sidebar}
          current={selected}
          beside={beside}
          onBeside={onBeside && selected !== null ? (item) => onBeside(item.terminalId) : undefined}
          overviewShown={selected === null && details === null}
          onOverview={() => onOpen(null)}
          onChoose={(item) => onOpen(item.terminalId)}
          needsYouCount={overview.needsYou.length}
          planners={planners}
        />

        <div className="min-w-0 flex-1 overflow-y-auto" hidden={selected !== null || details !== null}>
          <main className="mx-auto flex w-full max-w-[1376px] flex-col gap-7 px-8 pb-10 pt-6">
            {status === 'signed-out' && (
              <p className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
                This start-up link is no longer valid. Open the link Switchboard printed when it started.
              </p>
            )}

            {status === 'restarted' && (
              <p role="alert" className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
                Switchboard restarted, so this tab is signed out. Use the tab Switchboard opened when it started, or open the
                link it printed, then close this one.
              </p>
            )}

            {status === 'cookie-blocked' && (
              <p className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
                This browser blocked Switchboard&apos;s sign-in cookie, so it can&apos;t show your sessions. Install Google Chrome
                if you don&apos;t have it, then stop Switchboard with Ctrl+C in its terminal and run <code>switchboard</code> again:
                it opens in Chrome. Your agents keep running meanwhile.
              </p>
            )}

            {status === 'unreachable' && (
              <p className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
                Could not reach Switchboard. Open the start-up link again.
              </p>
            )}

            {overview.needsYou.length > 0 && (
              <section aria-labelledby="needs-you" className="flex flex-col gap-3">
                <h2 id="needs-you" className="m-0 text-[13px] font-semibold uppercase tracking-[0.06em] text-attn">
                  Needs you ({overview.needsYou.length})
                </h2>
                <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
                  {overview.needsYou.map((card) => <NeedsYouCard key={card.id} card={card} action={action(card)} />)}
                </div>
              </section>
            )}

            {overview.groups.map((group, index) => {
              const headingId = `project-${index}` // Not the path: ids cannot hold spaces.
              return (
                <section key={group.path} aria-labelledby={headingId} className="flex flex-col gap-3">
                  <div className="flex items-baseline gap-2.5">
                    <h2 id={headingId} className="m-0 text-lg font-bold">{group.project}</h2>
                    <span className="font-mono text-xs text-muted">{group.path}</span>
                  </div>
                  <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                    {group.sessions.map((card) => <SessionCard key={card.id} card={card} action={action(card)} />)}
                  </div>
                </section>
              )
            })}

            {(overview.earlier.length > 0 || olderRemaining > 0) && (
              // Sessions quiet for over a day, newest first, and older ones on request (issue #72).
              <section aria-labelledby="earlier" className="flex flex-col gap-3">
                <h2 id="earlier" className="m-0 text-lg font-bold text-muted">Earlier</h2>
                <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                  {overview.earlier.map((card) => <SessionCard key={card.id} card={card} action={action(card)} showProject />)}
                </div>
                {olderRemaining > 0 && (
                  <button type="button" onClick={onLoadOlder} disabled={loadingOlder}
                    className="self-start rounded-lg px-3 py-2 text-[13px] font-semibold text-accent hover:bg-raised disabled:opacity-50">
                    {loadingOlder ? 'Loading…' : `Load older sessions (${olderRemaining} more)`}
                  </button>
                )}
              </section>
            )}

            {empty && status === 'live' && <p className="m-0 text-muted">No sessions in the last 24 hours.</p>}
          </main>
        </div>

        {selected === null && shownSession && shownCard && (
          <div className="min-w-0 flex-1 overflow-y-auto px-8 pb-10 pt-6">
            <SessionDetails key={shownSession.id} session={shownSession} card={shownCard} onStarted={onStarted} now={now} />
          </div>
        )}

        {opened.map((id) => {
          const known = sessionOf(id)
          const shownTab = known !== null && paneTab?.terminal === id ? paneTab.tab : null
          const onDetailsTab = shownTab !== null
          const tab = (label: string, active: boolean, choose: () => void) => (
            <button type="button" role="tab" aria-selected={active} onClick={choose}
              className={`border-b-2 px-3 py-2 text-[13px] font-semibold ${active ? 'border-accent text-text' : 'border-transparent text-muted hover:text-text'}`}>
              {label}
            </button>
          )
          const isBeside = id === beside && selected !== null
          const title = terminalTitle(terminals.find((t) => t.id === id))
          // In the tab row when there is one, so it stays at hand on Details too (Codex review of #151).
          const closeSplit = isBeside && (
            <button type="button" onClick={onCloseBeside}
              className="whitespace-nowrap rounded-md border border-line px-3 py-1 text-[13px] font-semibold text-muted hover:bg-raised hover:text-text">
              Close split
            </button>
          )
          return (
            <div key={id} hidden={id !== selected && !isBeside}
              {...(isBeside ? { role: 'region', 'aria-label': `${title}, beside` } : {})}
              className={`flex min-w-0 flex-1 flex-col ${isBeside ? 'order-2 border-l-2 border-line' : 'order-1'}`}>
              {known && (
                <div className="flex shrink-0 items-center gap-2 border-b border-line bg-surface px-4">
                  <div role="tablist" aria-label="Terminal, details or shells" className="flex flex-1 gap-1">
                    {tab('Terminal', shownTab === null, () => setPaneTab(null))}
                    {tab('Details', shownTab === 'details', () => setPaneTab({ terminal: id, tab: 'details' }))}
                    {(known.session.backgroundShells?.length ?? 0) > 0 && tab(`Shells (${known.session.backgroundShells!.length})`, shownTab === 'shells', () => setPaneTab({ terminal: id, tab: 'shells' }))}
                  </div>
                  {closeSplit}
                </div>
              )}
              <div className="flex min-h-0 flex-1 flex-col" hidden={onDetailsTab}>
                {known && <AgentGraph key={known.session.id} agents={known.session.agents} reports={known.session.reports} parentLabel={agentName[known.session.kind]} now={now} />}
                <div className="min-h-0 flex-1">
                <TerminalView id={id} title={title} directory={terminals.find((t) => t.id === id)?.projectDirectory}
                  agent={terminals.find((t) => t.id === id)?.agent} needsYou={waiting.has(id)}
                  visible={(id === selected || isBeside) && !onDetailsTab && !hidden}
                  onEnded={() => onEnded(id)} actions={(
                    <>
                      {!known && closeSplit}
                      <EndAgent terminalId={id} onEnded={onTerminalsChanged} />
                    </>
                  )} />
                </div>
              </div>
              {shownTab === 'details' && known && (
                <div className="min-h-0 flex-1 overflow-y-auto px-8 pb-10 pt-6">
                  <SessionDetails key={known.session.id} session={known.session} card={known.card} runningHere terminalId={id} now={now} />
                </div>
              )}
              {shownTab === 'shells' && known && (
                <div className="min-h-0 flex-1 overflow-y-auto px-8 pb-10 pt-6">
                  <BackgroundShells shells={known.session.backgroundShells ?? []} terminalId={id} />
                </div>
              )}
            </div>
          )
        })}
      </div>
    </div>
  )
}

const agentName: Record<OwnedTerminal['agent'], string> = { claudeCode: 'Claude Code', codex: 'Codex' }

/** "Codex · Voxa": the agent and its project folder's name. */
function terminalTitle(terminal: OwnedTerminal | undefined): string {
  if (!terminal) return 'Terminal'
  const project = terminal.projectDirectory.split('/').filter(Boolean).at(-1) ?? terminal.projectDirectory
  return `${agentName[terminal.agent]} · ${project}`
}
