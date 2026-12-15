import { useEffect, useState } from 'react'
import { AgentBadge, StateMark } from './Cards'
import type { Sidebar, SidebarItem } from './overview'

type Need = keyof Sidebar

/**
 * The session sidebar: the overview, then the agents Switchboard runs, by what they need from Simon, most urgent first
 * (Simon, 2026-12-10: "really unclear which sessions I am actively working on"). Agents running elsewhere stay on the
 * overview. Each line opens its agent's terminal in one click.
 */
export function SessionSidebar({ sidebar, current, beside = null, onBeside, overviewShown = current === null, onOverview, onChoose, needsYouCount = sidebar.needsYou.length, planners }: {
  sidebar: Sidebar
  /** The terminal shown, or null. */
  current: string | null
  /** The terminal beside the current one in split view. */
  beside?: string | null
  /** Opens an agent beside the one on screen; absent when nothing is on screen. */
  onBeside?: (item: SidebarItem) => void
  /** Whether the overview is on screen: not while a terminal or a session's details are (Codex review of #129). */
  overviewShown?: boolean
  onOverview: () => void
  onChoose: (item: SidebarItem) => void
  /** The terminals plans run their planners in, marked Planner (#170). */
  planners?: ReadonlySet<string>
  /** Every session waiting for Simon, those running elsewhere included: the overview shows them all. */
  needsYouCount?: number
}) {
  // shrink-0: in a list longer than the panel, the column would otherwise squeeze each line and clip its second line.
  const row = 'relative flex w-full shrink-0 items-start gap-2 overflow-hidden rounded-lg px-2.5 text-left'
  const empty = sections.every(({ need }) => (sidebar[need] ?? []).length === 0)
  // The line on screen is highlighted when chosen; a click anywhere else takes the highlight away, and the line shows its
  // section's colour again, while its terminal stays on screen (Simon, 2026-12-10).
  const [highlighted, setHighlighted] = useState(current)
  const [shownFor, setShownFor] = useState(current)
  if (current !== shownFor) {
    setShownFor(current) // Another agent on screen is highlighted afresh: state that follows a prop, set during render.
    setHighlighted(current)
  }
  useEffect(() => {
    const away = (event: PointerEvent) => {
      const line = event.target instanceof Element ? event.target.closest('[data-terminal]') : null
      if (line?.getAttribute('data-terminal') !== current) setHighlighted(null)
    }
    document.addEventListener('pointerdown', away, true)
    return () => document.removeEventListener('pointerdown', away, true)
  }, [current])

  const line = (item: SidebarItem, need: Need) => {
    const isCurrent = item.terminalId === current && highlighted === current
    const word = needWords(item)[need]
    const wordId = `need-${item.terminalId}`
    const planner = planners?.has(item.terminalId) ?? false
    const besideOffered = onBeside && item.terminalId !== current && item.terminalId !== beside
    return (
      <div key={item.terminalId} className="group relative shrink-0">
      <button
        type="button"
        aria-current={item.terminalId === current ? 'page' : undefined}
        data-terminal={item.terminalId}
        aria-label={`${item.agent}${planner ? ' planner' : ''} in ${item.name}`}
        aria-describedby={wordId}
        data-current={isCurrent ? 'true' : undefined}
        data-need={need}
        data-beside={item.terminalId === beside ? 'true' : undefined}
        onClick={() => {
          setHighlighted(item.terminalId)
          onChoose(item)
        }}
        className={`${row} ${need === 'idle' ? 'py-1.5' : 'py-2'} ${isCurrent ? 'bg-accent text-bg' : looks[need]} ${item.terminalId === beside ? 'outline outline-1 -outline-offset-1 outline-accent' : ''}`}
      >
        <span className="flex h-5 w-[18px] shrink-0 items-center justify-center">
          {(need === 'needsYou' || need === 'working') && <StateMark state={item.state} />}
          {need === 'yourTurn' && item.unread && <span data-mark="new-reply" aria-hidden="true" className="size-2.5 rounded-full bg-ok" />}
        </span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="flex h-5 min-w-0 items-center gap-1.5">
            <span className={`min-w-0 truncate leading-5 ${isCurrent || item.unread ? 'font-bold text-text' : names[need]}`}>{item.name}</span>
            <AgentBadge agent={item.agent} compact />
            {planner && (
              <span aria-hidden="true" className={`shrink-0 whitespace-nowrap rounded-md border px-1.5 text-[11px] font-semibold leading-[16px] ${
                isCurrent ? 'border-bg/60 text-bg' : 'border-accent text-accent'}`}>Planner</span>
            )}
          </span>
          <span className={`flex min-w-0 gap-2 text-[12px] leading-4 ${isCurrent ? 'text-bg/80' : 'text-muted'}`}>
            <span className="min-w-0 flex-1 truncate">{item.label}</span>
            {need === 'working'
              // The heading, the tint, the spinner and the light already say it: the word is for screen readers.
              ? <span id={wordId} className="sr-only">{word}</span>
              : <span id={wordId} className={`shrink-0 ${isCurrent ? '' : wordColours[need]}`}>{word}</span>}
          </span>
        </span>
        {need === 'working' && (
          <span data-motion="sweep" aria-hidden="true"
            className="absolute inset-x-0 bottom-0 h-0.5 bg-[linear-gradient(90deg,transparent_35%,var(--working)_50%,transparent_65%)] bg-size-[250%_100%] motion-safe:animate-sweep motion-reduce:hidden" />
        )}
      </button>
      {besideOffered && (
        <button type="button" aria-label={`Open ${item.agent} in ${item.name} beside`} title="Open beside"
          onClick={() => onBeside(item)}
          className="absolute right-1.5 top-1.5 flex size-7 items-center justify-center rounded-md border border-line bg-surface text-muted opacity-0 hover:text-text focus-visible:opacity-100 group-hover:opacity-100">
          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
            <rect x="3" y="4" width="18" height="16" rx="2" /><path d="M12 4v16" />
          </svg>
        </button>
      )}
      </div>
    )
  }

  return (
    <nav aria-label="Sessions" className="flex w-72 shrink-0 flex-col gap-0.5 overflow-y-auto border-r border-line bg-surface px-2.5 py-3 text-[13px]">
      <button type="button" aria-current={overviewShown ? 'page' : undefined} onClick={onOverview}
        className={`${row} py-2 ${overviewShown ? 'bg-accent text-bg' : 'hover:bg-raised'} items-center font-semibold`}>
        <span className="flex-1">Overview</span>
        {needsYouCount > 0 && (
          <>
            <span className="sr-only">, {needsYouCount} needs you</span>
            <span className="rounded-md bg-attn-tint px-1.5 text-xs font-bold text-attn" aria-hidden="true">{needsYouCount}</span>
          </>
        )}
      </button>

      {sections.map(({ need, title, colour }) => sidebar[need].length > 0 && (
        <section key={need} aria-label={title} className="flex flex-col gap-0.5">
          <h2 className={`m-0 mt-4 mb-1 px-2.5 text-[11px] font-bold uppercase tracking-[0.07em] ${colour}`}>
            {title} ({sidebar[need].length})
          </h2>
          {(sidebar[need] ?? []).map((item) => line(item, need))}
        </section>
      ))}

      {empty && (
        <p className="m-0 mt-4 px-2.5 text-[12px] leading-5 text-muted">
          No agent runs in Switchboard. Start one with New agent; the overview shows those running elsewhere.
        </p>
      )}
    </nav>
  )
}

const sections: { need: Need; title: string; colour: string }[] = [
  { need: 'needsYou', title: 'Needs you', colour: 'text-attn' },
  { need: 'yourTurn', title: 'Your turn', colour: 'text-ok' },
  { need: 'background', title: 'Background', colour: 'text-muted' },
  { need: 'working', title: 'Working', colour: 'text-working' },
  { need: 'idle', title: 'Idle', colour: 'text-muted' },
]

/** Amber waits for an answer, green for his next message (a dot if its reply is unread), blue works; an idle line is plain. */
const looks: Record<Need, string> = {
  needsYou: 'bg-attn-tint shadow-[inset_4px_0_0_var(--attn)] hover:bg-attn/20',
  yourTurn: 'bg-ok/10 shadow-[inset_4px_0_0_var(--ok)] hover:bg-ok/20',
  working: 'bg-working/15 shadow-[inset_4px_0_0_var(--working)] hover:bg-working/25',
  background: 'bg-raised shadow-[inset_4px_0_0_var(--muted)] hover:bg-working/10',
  idle: 'hover:bg-raised',
}
const names: Record<Need, string> = { needsYou: 'font-bold text-text', yourTurn: 'font-semibold text-text', working: 'font-semibold text-text', background: 'font-semibold text-text', idle: 'font-medium text-muted' }
const wordColours: Record<Need, string> = { needsYou: 'font-semibold text-attn', yourTurn: 'font-semibold text-ok', working: '', background: '', idle: '' }

/** What each line needs from Simon, in words as well as colour (WCAG 1.4.1). */
const needWords = (item: SidebarItem): Record<Need, string> => ({
  needsYou: `Needs you · ${item.age}`,
  yourTurn: `${item.unread ? 'New reply' : 'Your turn'} · ${item.age}`,
  working: 'Working',
  background: 'Background',
  idle: `Idle · ${item.age}`,
})
