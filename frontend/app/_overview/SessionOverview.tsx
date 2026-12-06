'use client'

import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { applyMessage, connect, signIn, type Sessions, type StreamStatus } from './live'
import { buildOverview, type Card, type Overview as OverviewData } from './overview'
import { NewAgent } from './NewAgent'
import { loadTerminals, stopTerminal, type OwnedTerminal } from './terminals'

const TerminalRefreshMs = 5000

export type PageStatus = StreamStatus | 'signed-out' | 'unreachable'

const statusText: Record<PageStatus, string> = {
  connecting: 'Connecting…',
  live: 'Live',
  reconnecting: 'Reconnecting…',
  'signed-out': 'Signed out',
  unreachable: 'Not reachable',
}

/** The overview (PRD UI-01, UI-02), kept up to date from the session stream without reloading. */
export default function SessionOverview() {
  const [sessions, setSessions] = useState<Sessions>(new Map())
  const [status, setStatus] = useState<PageStatus>('connecting')
  const [now, setNow] = useState(() => new Date())
  const [terminals, setTerminals] = useState<OwnedTerminal[]>([])
  const mounted = useRef(false)
  const refreshTerminals = useCallback(() => {
    loadTerminals().then((list) => {
      if (mounted.current) setTerminals(list) // A refresh that answers after the page closed changes nothing.
    })
  }, [])

  useEffect(() => {
    let close = () => {}
    mounted.current = true
    let terminalPoll: ReturnType<typeof setInterval> | undefined
    let stopped = false
    signIn(window).then((result) => {
      if (stopped) return
      if (result === 'refused' || result === 'unreachable') {
        setStatus(result === 'refused' ? 'signed-out' : 'unreachable')
        return
      }

      close = connect(EventSource, (type, data) => setSessions((current) => applyMessage(current, type, data)), setStatus)
      // Terminals start and end while the page is open, so the list is read again every few seconds.
      refreshTerminals()
      terminalPoll = setInterval(refreshTerminals, TerminalRefreshMs)
    })
    const clock = setInterval(() => setNow(new Date()), 1000) // Keeps the ages current.
    return () => {
      stopped = true
      mounted.current = false
      close()
      clearInterval(clock)
      clearInterval(terminalPoll)
    }
  }, [refreshTerminals])

  const overview = useMemo(() => buildOverview([...sessions.values()], now), [sessions, now])
  return <OverviewView overview={overview} status={status} terminals={terminals} onTerminalsChanged={refreshTerminals} />
}

export function OverviewView({ overview, status, terminals = [], onTerminalsChanged = () => {} }: {
  overview: OverviewData
  status: PageStatus
  terminals?: OwnedTerminal[]
  onTerminalsChanged?: () => void
}) {
  // Folders Simon worked in recently: those of the sessions on screen, then those of the terminals.
  const recentProjects = [...new Set([...overview.groups.map((g) => g.path), ...terminals.map((t) => t.projectDirectory)])].filter(Boolean)
  const empty = overview.needsYou.length === 0 && overview.groups.length === 0
  return (
    <div className="flex min-h-full flex-col">
      <header className="flex flex-wrap items-center gap-4 border-b border-line bg-surface px-8 py-3.5">
        <div className="flex items-center gap-2.5">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" className="text-accent" aria-hidden="true">
            <circle cx="5" cy="6" r="2" /><circle cx="5" cy="18" r="2" /><circle cx="19" cy="12" r="2" /><path d="M7 6h4l4 6M7 18h4l4-6" />
          </svg>
          <h1 className="m-0 text-[17px] font-bold tracking-tight">Switchboard</h1>
        </div>
        <div className="flex-auto" />
        {status !== 'signed-out' && status !== 'unreachable' && <NewAgent recentProjects={recentProjects} onStarted={onTerminalsChanged} />}
        <span className="flex items-center gap-1.5 text-[13px] text-muted">
          <span className={`size-2 rounded-full ${status === 'live' ? 'bg-ok' : 'bg-attn'}`} aria-hidden="true" />
          {statusText[status]}
        </span>
      </header>

      <main className="mx-auto flex w-full max-w-[1376px] flex-col gap-7 px-8 pb-10 pt-6">
        {status === 'signed-out' && (
          <p className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
            This start-up link is no longer valid. Open the link Switchboard printed when it started.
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
              Needs you · {overview.needsYou.length}
            </h2>
            <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
              {overview.needsYou.map((card) => <NeedsYouCard key={card.id} card={card} />)}
            </div>
          </section>
        )}

        {terminals.length > 0 && <TerminalList terminals={terminals} onChanged={onTerminalsChanged} />}

        {overview.groups.map((group, index) => {
          const headingId = `project-${index}` // Not the path: ids cannot hold spaces.
          return (
            <section key={group.path} aria-labelledby={headingId} className="flex flex-col gap-3">
              <div className="flex items-baseline gap-2.5">
                <h2 id={headingId} className="m-0 text-lg font-bold">{group.project}</h2>
                <span className="font-mono text-xs text-muted">{group.path}</span>
              </div>
              <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                {group.sessions.map((card) => <SessionCard key={card.id} card={card} />)}
              </div>
            </section>
          )
        })}

        {empty && status === 'live' && <p className="m-0 text-muted">No sessions in the last 24 hours.</p>}
      </main>
    </div>
  )
}

const dotColour: Record<Card['state'], string> = { needsYou: 'bg-attn', working: 'bg-working', finished: 'bg-ok', idle: 'bg-muted' }

function AgentBadge({ agent }: { agent: string }) {
  const colours = agent === 'Codex' ? 'bg-codex-tint text-codex' : 'bg-claude-tint text-claude'
  return <span className={`rounded-md px-2 py-0.5 text-xs font-semibold ${colours}`}>{agent}</span>
}

function NeedsYouCard({ card }: { card: Card }) {
  return (
    <article className="flex flex-col gap-3 rounded-xl border border-attn bg-surface px-5 py-[18px] shadow-[0_0_0_3px_var(--attn-tint)]">
      <div className="flex flex-wrap items-center gap-2">
        <AgentBadge agent={card.agent} />
        <span className="font-mono text-xs text-muted">{card.branch}</span>
        <div className="flex-auto" />
        <span className="text-xs text-muted">{card.age}</span>
      </div>
      <div className="flex items-center gap-2 font-semibold text-attn">
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
          <circle cx="12" cy="12" r="9" /><path d="M12 7v6M12 16.5v.5" />
        </svg>
        {card.stateLabel}
      </div>
      {card.attentionDetail && (
        <pre className="m-0 whitespace-pre-wrap rounded-lg bg-bg px-3 py-2.5 font-mono text-[12.5px]">{card.attentionDetail}</pre>
      )}
      {card.lastMessage && <p className="m-0 line-clamp-3 text-muted">{card.lastMessage}</p>}
      <CardFooter card={card} />
    </article>
  )
}

function SessionCard({ card }: { card: Card }) {
  return (
    <article className="flex flex-col gap-2.5 rounded-xl border border-line bg-surface px-[18px] py-4">
      <div className="flex flex-wrap items-center gap-2">
        <AgentBadge agent={card.agent} />
        <span className="font-mono text-xs text-muted">{card.branch}</span>
      </div>
      <div className="flex items-center gap-2 font-semibold">
        <span className={`size-[9px] rounded-full ${dotColour[card.state]}`} aria-hidden="true" />
        {card.stateLabel}
      </div>
      <div className="font-mono text-[12.5px]">{card.activity}</div>
      {card.lastMessage && <p className="m-0 line-clamp-3 text-muted">{card.lastMessage}</p>}
      <CardFooter card={card} />
    </article>
  )
}

function CardFooter({ card }: { card: Card }) {
  return (
    <div className="flex flex-wrap gap-3.5 border-t border-line pt-2 text-[12.5px] text-muted">
      <span>{card.tokens}</span>
      <span>{card.age}</span>
    </div>
  )
}

const agentName: Record<OwnedTerminal['agent'], string> = { claudeCode: 'Claude Code', codex: 'Codex' }

/** The terminals Switchboard started (PRD CTL-02); each opens live in its own tab and can be stopped (CTL-03). */
function TerminalList({ terminals, onChanged }: { terminals: OwnedTerminal[]; onChanged: () => void }) {
  return (
    <section aria-labelledby="terminals" className="flex flex-col gap-3">
      <h2 id="terminals" className="m-0 text-[13px] font-semibold uppercase tracking-[0.06em] text-muted">
        Terminals · {terminals.length}
      </h2>
      <ul className="m-0 flex list-none flex-col gap-2 p-0">
        {terminals.map((terminal) => <TerminalRow key={terminal.id} terminal={terminal} onChanged={onChanged} />)}
      </ul>
    </section>
  )
}

function TerminalRow({ terminal, onChanged }: { terminal: OwnedTerminal; onChanged: () => void }) {
  const [confirming, setConfirming] = useState(false)
  const [stopping, setStopping] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const agent = agentName[terminal.agent]
  const project = terminal.projectDirectory.split('/').filter(Boolean).at(-1) ?? terminal.projectDirectory

  async function stop() {
    setStopping(true)
    const failure = await stopTerminal(terminal.id)
    setStopping(false)
    setConfirming(false)
    setError(failure)
    if (failure === null) onChanged()
  }

  return (
    <li className="flex flex-wrap items-center gap-3 rounded-xl border border-line bg-surface px-4 py-3">
      <AgentBadge agent={agent} />
      <span className="font-semibold">{project}</span>
      <span className="font-mono text-xs text-muted">{terminal.projectDirectory}</span>
      {terminal.exited && <span className="rounded-md bg-raised px-2 py-0.5 text-xs text-muted">Ended</span>}
      <div className="flex-auto" />
      {confirming ? (
        <>
          <span className="text-[13px] text-attn">Stop this agent? It ends the agent and its terminal.</span>
          <button type="button" onClick={stop} disabled={stopping} className="rounded-lg bg-attn disabled:opacity-50 px-3 py-1 text-[13px] font-semibold text-bg">Stop agent</button>
          <button type="button" onClick={() => setConfirming(false)} className="rounded-lg border border-line px-3 py-1 text-[13px]">Cancel</button>
        </>
      ) : (
        <>
          <a
            href={`/terminal.html?id=${encodeURIComponent(terminal.id)}`}
            target="_blank"
            rel="noopener"
            aria-label={`Open terminal: ${agent} in ${project}`}
            className="rounded-lg border border-line px-3 py-1 text-[13px] font-semibold text-accent no-underline hover:bg-raised"
          >
            Open
          </a>
          <button type="button" onClick={() => setConfirming(true)} className="rounded-lg border border-line px-3 py-1 text-[13px] text-muted hover:bg-raised">
            Stop
          </button>
        </>
      )}
      {error && <p role="alert" className="m-0 w-full text-[13px] text-attn">{error}</p>}
    </li>
  )
}
