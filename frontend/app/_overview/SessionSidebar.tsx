import { AgentBadge } from './Cards'
import type { Sidebar, SidebarItem } from './overview'

/**
 * The session sidebar (Simon's review, point 6): the overview, then every session, those that need Simon first, then
 * those Switchboard runs, then the rest by project. A session Switchboard runs opens its live terminal; any other opens
 * its details. Each choice is one click away.
 */
export function SessionSidebar({ sidebar, current, onOverview, onChoose }: {
  sidebar: Sidebar
  /** The terminal or session shown, or null for the overview. */
  current: string | null
  onOverview: () => void
  onChoose: (item: SidebarItem) => void
}) {
  const needsYou = sidebar.needsYou.length
  const row = 'flex w-full items-start gap-2 rounded-lg px-2.5 py-2 text-left hover:bg-raised aria-[current=page]:bg-raised aria-[current=page]:shadow-[inset_2px_0_0_var(--accent)]'
  const choose = (item: SidebarItem, label: string) => (
    <button
      key={item.id}
      type="button"
      aria-current={current !== null && (item.terminalId ?? item.id) === current ? 'page' : undefined}
      aria-label={label}
      onClick={() => onChoose(item)}
      className={row}
    >
      <StateMark state={item.state} />
      <span className="flex min-w-0 flex-1 flex-col gap-0.5">
        <span className="flex min-w-0 items-center gap-1.5">
          <span className="truncate font-semibold">{item.name}</span>
          <AgentBadge agent={item.agent} />
          {item.terminalId && (
            <svg role="img" aria-label="Runs in Switchboard" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" className="shrink-0 text-accent">
              <path d="M4 7l5 5-5 5" /><path d="M12 18h8" />
            </svg>
          )}
        </span>
        <span className="flex min-w-0 gap-2 text-[12px] text-muted">
          <span className="min-w-0 flex-1 truncate">{item.label}</span>
          <span className="shrink-0">{item.age}</span>
        </span>
      </span>
    </button>
  )
  const heading = (text: string, colour = 'text-muted') => (
    <h2 className={`m-0 mt-4 mb-1 px-2.5 text-[11px] font-bold uppercase tracking-[0.07em] ${colour}`}>{text}</h2>
  )

  return (
    <nav aria-label="Sessions" className="flex w-72 shrink-0 flex-col gap-0.5 overflow-y-auto border-r border-line bg-surface px-2.5 py-3 text-[13px]">
      <button type="button" aria-current={current === null ? 'page' : undefined} onClick={onOverview} className={`${row} items-center font-semibold`}>
        <span className="flex-1">Overview</span>
        {needsYou > 0 && (
          <>
            <span className="sr-only">, {needsYou} needs you</span>
            <span className="rounded-md bg-attn-tint px-1.5 text-xs font-bold text-attn" aria-hidden="true">{needsYou}</span>
          </>
        )}
      </button>

      {needsYou > 0 && heading('Needs you', 'text-attn')}
      {sidebar.needsYou.map((item) => choose(item, `${item.agent} in ${item.name}`))}

      {sidebar.inSwitchboard.length > 0 && heading('In Switchboard')}
      {sidebar.inSwitchboard.map((item) => choose(item, `${item.agent} in ${item.name}`))}

      {sidebar.projects.map((group) => (
        <div key={group.path} className="flex flex-col gap-0.5">
          {heading(group.project)}
          {group.items.map((item) => choose(item, `${item.agent} on ${item.name} in ${group.project}`))}
        </div>
      ))}
    </nav>
  )
}

/** Working, needs you, finished or idle, at a glance. */
function StateMark({ state }: { state: SidebarItem['state'] }) {
  return (
    <span className="mt-0.5 flex size-[18px] shrink-0 items-center justify-center" aria-hidden="true">
      {state === 'working' && <span className="size-3 rounded-full border-2 border-working/25 border-t-working" />}
      {state === 'needsYou' && <span className="size-2.5 rounded-full bg-attn" />}
      {state === 'finished' && (
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" className="text-ok">
          <path d="M5 12.5l4.5 4.5L19 7.5" />
        </svg>
      )}
      {state === 'idle' && <span className="size-2 rounded-full bg-muted/60" />}
    </span>
  )
}
