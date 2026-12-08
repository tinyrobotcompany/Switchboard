import type { Card } from './overview'

// The overview's session cards (PRD UI-01, UI-02).

export const dotColour: Record<Card['state'], string> = { needsYou: 'bg-attn', working: 'bg-working', finished: 'bg-ok', idle: 'bg-muted' }

export function AgentBadge({ agent }: { agent: string }) {
  const colours = agent === 'Codex' ? 'bg-codex-tint text-codex' : 'bg-claude-tint text-claude'
  return <span className={`rounded-md px-2 py-0.5 text-xs font-semibold ${colours}`}>{agent}</span>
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
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
          <circle cx="12" cy="12" r="9" /><path d="M12 7v6M12 16.5v.5" />
        </svg>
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

export function SessionCard({ card, action }: { card: Card; action?: CardAction }) {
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
