import type { Card } from './overview'

// The overview's session cards (PRD UI-01, UI-02).


/** Working, needs you, finished or idle, at a glance: working spins and needing Simon pulses, unless motion is reduced. */
export function StateMark({ state }: { state: Card['state'] }) {
  return (
    <span className="flex size-[18px] shrink-0 items-center justify-center" aria-hidden="true">
      {state === 'working' && (
        <span data-motion="spin" className="size-3 rounded-full border-2 border-working/25 border-t-working motion-safe:animate-spin" />
      )}
      {state === 'needsYou' && <span data-motion="pulse" className="size-2.5 rounded-full bg-attn motion-safe:animate-attention" />}
      {state === 'finished' && (
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" className="text-ok">
          <path d="M5 12.5l4.5 4.5L19 7.5" />
        </svg>
      )}
      {state === 'background' && <span className="size-2.5 rounded-sm border-2 border-muted" />}
      {state === 'idle' && <span className="size-2 rounded-full bg-muted/60" />}
    </span>
  )
}

export function AgentBadge({ agent, compact = false }: { agent: string; compact?: boolean }) {
  const colours = agent === 'Codex' ? 'bg-codex-tint text-codex' : 'bg-claude-tint text-claude'
  // Never wraps: a two-line tag made the sidebar's lines uneven (Simon, 2026-12-09).
  const size = compact ? 'px-1.5 text-[11px] leading-[18px]' : 'px-2 py-0.5 text-xs'
  return <span className={`shrink-0 whitespace-nowrap rounded-md font-semibold ${size} ${colours}`}>{agent}</span>
}

/** What a card's button does: open the terminal Switchboard runs it in, or show the details of one running elsewhere. */
export type CardAction = { label: 'Open terminal' | 'Details'; run: () => void }

export function NeedsYouCard({ card, action }: { card: Card; action?: CardAction }) {
  return (
    <article className="flex flex-col gap-3 rounded-xl border border-attn bg-surface px-5 py-[18px] shadow-[0_0_0_3px_var(--attn-tint)]">
      <div className="flex flex-wrap items-center gap-2">
        <AgentBadge agent={card.agent} />
        <span className="font-mono text-xs text-muted">{card.branch}</span>
        <div className="flex-auto" />
        <span className="text-xs text-muted">{card.age}</span>
      </div>
      <div className="flex items-center gap-2 font-semibold text-attn">
        <StateMark state="needsYou" />
        {card.stateLabel}
      </div>
      {card.attentionDetail && (
        <pre className="m-0 whitespace-pre-wrap rounded-lg bg-bg px-3 py-2.5 font-mono text-[12.5px]">{card.attentionDetail}</pre>
      )}
      {card.lastMessage && <p className="m-0 line-clamp-3 text-muted">{card.lastMessage}</p>}
      <CardFooter card={card} action={action} />
    </article>
  )
}

/** `showProject`: in a list mixing projects, such as Earlier, the card names its own. */
export function SessionCard({ card, action, showProject = false }: { card: Card; action?: CardAction; showProject?: boolean }) {
  return (
    <article className="relative flex flex-col gap-2.5 overflow-hidden rounded-xl border border-line bg-surface px-[18px] py-4">
      {card.state === 'working' && (
        <span data-motion="sweep" aria-hidden="true"
          className="absolute inset-x-0 top-0 h-0.5 bg-[linear-gradient(90deg,transparent_35%,var(--working)_50%,transparent_65%)] bg-size-[250%_100%] motion-safe:animate-sweep motion-reduce:hidden" />
      )}
      <div className="flex flex-wrap items-center gap-2">
        <AgentBadge agent={card.agent} />
        {showProject && <span className="font-semibold">{card.project}</span>}
        <span className="font-mono text-xs text-muted">{card.branch}</span>
      </div>
      <div className="flex items-center gap-2 font-semibold">
        <StateMark state={card.state} />
        {card.stateLabel}
      </div>
      <div className="font-mono text-[12.5px]">{card.activity}</div>
      {card.lastMessage && <p className="m-0 line-clamp-3 text-muted">{card.lastMessage}</p>}
      <CardFooter card={card} action={action} />
    </article>
  )
}

function CardFooter({ card, action }: { card: Card; action?: CardAction }) {
  return (
    <div className="flex flex-wrap items-center gap-3.5 border-t border-line pt-2 text-[12.5px] text-muted">
      <span>{card.tokens}</span>
      <span>{card.age}</span>
      {action && (
        <button type="button" onClick={action.run} className="ml-auto rounded-lg border border-line px-3 py-1 text-[13px] font-semibold text-accent hover:bg-raised">
          {action.label}
        </button>
      )}
    </div>
  )
}
