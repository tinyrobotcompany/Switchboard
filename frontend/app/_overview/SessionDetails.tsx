'use client'

import { useEffect, useState } from 'react'
import { AgentBadge } from './Cards'
import { Markdown } from './Markdown'
import { ReportCards } from './ReportCards'
import { loadMessages, type RecentMessage } from './messages'
import type { Card } from './overview'
import { BackgroundShells } from './BackgroundShells'
import { SubAgents } from './SubAgents'
import { resumeSession } from './terminals'
import type { SessionSnapshot } from './types'

/**
 * A session's details (Simon's review, points 1 and 6): what it is doing or waiting for. One running elsewhere can be
 * continued in a terminal here, which runs `claude --resume` or `codex resume` in its start folder.
 */
export function SessionDetails({ session, card, onStarted = () => {}, runningHere = false, terminalId, onOpenTerminal, now = new Date() }: {
  session: SessionSnapshot
  card: Card
  onStarted?: (terminalId: string) => void
  /** It already runs in a terminal here, so there is nothing to continue. */
  runningHere?: boolean
  terminalId?: string
  onOpenTerminal?: () => void
  now?: Date
}) {
  const [starting, setStarting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // Two programs on one conversation get in each other's way (Simon's test of 2026-12-08), so a session active in
  // the last 10 minutes is continued only once Simon says it is closed where it runs (issue #100).
  // The confirmation holds for this session at this activity only: if it runs again, or for another session, the
  // guard asks again.
  const activity = `${session.id}@${card.lastActivityAt}`
  const [closedAt, setClosedAt] = useState<string | null>(null)
  const blocked = card.recentlyActive && closedAt !== activity
  // Kept with the session it belongs to, so another session's conversation is never shown, even for a moment.
  const [loaded, setLoaded] = useState<{ sessionId: string; messages: RecentMessage[] } | null>(null)
  const messages = loaded?.sessionId === session.id ? loaded.messages : null
  // Read when the details open, and again on every update of the session (each arrives as a new snapshot object),
  // so the conversation follows it live, even for a log line without a time or one repeating the last message.
  useEffect(() => {
    let current = true
    loadMessages(session.id).then((list) => {
      if (current) setLoaded({ sessionId: session.id, messages: list })
    })
    return () => {
      current = false
    }
  }, [session])
  const command = session.kind === 'codex' ? 'codex resume' : 'claude --resume'

  async function continueHere() {
    setStarting(true)
    setError(null)
    const result = await resumeSession(session.id)
    setStarting(false)
    if ('error' in result) setError(result.error)
    else onStarted(result.terminal.id)
  }

  const fact = (label: string, value: string, attention = false) => (
    <div className="rounded-[10px] border border-line bg-surface px-3.5 py-3">
      <div className="text-xs text-muted">{label}</div>
      <div className={`mt-1 font-semibold ${attention ? 'text-attn' : ''}`}>{value}</div>
    </div>
  )

  return (
    <section aria-labelledby="session-details" className="flex max-w-[880px] flex-col gap-5">
      <div className="flex flex-wrap items-center gap-2.5">
        <AgentBadge agent={card.agent} />
        <h2 id="session-details" className="m-0 text-[22px] font-bold">{card.project}</h2>
        <span className="font-mono text-[12.5px] text-muted">{card.branch}</span>
        <span className={`rounded-full px-2.5 py-0.5 text-[12.5px] font-semibold ${card.state === 'needsYou' ? 'bg-attn-tint text-attn' : 'bg-raised'}`}>
          {card.stateLabel}
        </span>
        <span className="text-[12.5px] text-muted">{runningHere ? 'Runs in a terminal here' : 'Runs in another terminal · read only here'}</span>
      </div>

      {!runningHere && (
      <div className="flex flex-wrap items-center gap-3.5 rounded-xl border border-line bg-surface px-[18px] py-4">
        <div className="flex min-w-0 flex-[1_1_360px] flex-col gap-1">
          <strong className="text-[15px]">Continue this conversation in a terminal here</strong>
          <span className="text-muted">
            Starts <code className="font-mono text-[12.5px] text-text">{command}</code> in a new terminal in this window, in the
            folder this session was started in. It then appears under Running here.
          </span>
        </div>
        <button type="button" onClick={continueHere} disabled={starting || blocked} className="rounded-lg bg-accent px-4 py-2.5 font-semibold text-bg disabled:opacity-50">
          {starting ? 'Starting…' : 'Continue in terminal'}
        </button>
        {blocked ? (
          <div className="flex basis-full flex-wrap items-center gap-3 rounded-lg bg-attn-tint px-3 py-2.5 text-[13px] text-attn">
            <span className="flex-1">Still active in another terminal (last activity {card.age}). Close it there first.</span>
            <button type="button" onClick={() => setClosedAt(activity)} className="rounded-lg border border-attn px-3 py-1 font-semibold">
              I&apos;ve closed it
            </button>
          </div>
        ) : (
          <p className="m-0 basis-full rounded-lg bg-attn-tint px-3 py-2.5 text-[13px] text-attn">
            If it is still open in another terminal, close it there first: two programs on one conversation get in each other&apos;s way.
          </p>
        )}
        {error && <p role="alert" className="m-0 basis-full text-[13px] text-attn">{error}</p>}
      </div>
      )}

      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        {fact(card.state === 'needsYou' ? 'Waiting for' : 'State', card.stateLabel, card.state === 'needsYou')}
        {fact('Model', session.model ?? 'not known')}
        {fact('Tokens', card.tokens)}
        {fact('Last active', card.age)}
      </div>

      {card.attentionDetail && (
        <div className="flex flex-col gap-2">
          <h3 className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">What it asks</h3>
          <pre className="m-0 whitespace-pre-wrap rounded-[10px] border border-attn bg-surface px-3.5 py-3 font-mono text-[13px]">{card.attentionDetail}</pre>
        </div>
      )}

      {session.currentTool && (
        <div className="flex flex-col gap-2">
          <h3 className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">Doing now</h3>
          <div className="font-mono text-[13px]">{card.activity}</div>
        </div>
      )}

      {(session.backgroundShells?.length ?? 0) > 0 && <BackgroundShells shells={session.backgroundShells!} terminalId={runningHere ? terminalId : undefined} />}

      <ReportCards reports={session.reports ?? []} agents={session.agents} now={now} />

      {messages && messages.length > 0 ? (
        <div className="flex flex-col gap-2">
          <h3 id="recent-conversation" className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">Recent conversation</h3>
          <ol aria-labelledby="recent-conversation" className="m-0 flex list-none flex-col gap-2.5 p-0">
            {messages.map((message, index) => (
              <li key={index} className={`flex max-w-[85%] flex-col gap-1 rounded-[10px] px-3.5 py-2.5 ${message.role === 'user' ? 'self-end bg-raised' : 'border border-line bg-surface'}`}>
                <span className="text-[11.5px] font-semibold text-muted">{message.role === 'user' ? 'You' : card.agent}</span>
                <Markdown text={message.text} />
              </li>
            ))}
          </ol>
        </div>
      ) : card.lastMessage && (
        <div className="flex flex-col gap-2">
          <h3 className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">Last message</h3>
          <div className="rounded-[10px] border border-line bg-surface px-3.5 py-3"><Markdown text={card.lastMessage} /></div>
        </div>
      )}

      {session.agents.length > 0 && <SubAgents key={session.id} agents={session.agents} reports={session.reports} now={now} onOpenTerminal={onOpenTerminal} />}
    </section>
  )
}
