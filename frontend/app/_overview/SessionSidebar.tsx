import { AgentBadge, StateMark } from './Cards'
import type { Sidebar, SidebarItem } from './overview'

/**
 * The session sidebar (Simon's review, point 6): the overview, then every session, those that need Simon first, then
 * those Switchboard runs, then the rest by project. A session Switchboard runs opens its live terminal; any other opens
 * its details. Each choice is one click away.
 */
export function SessionSidebar({ sidebar, current, onOverview, onChoose, olderRemaining = 0, loadingOlder = false, onLoadOlder = () => {} }: {
  sidebar: Sidebar
  /** The terminal or session shown, or null for the overview. */
  current: string | null
  onOverview: () => void
  onChoose: (item: SidebarItem) => void
  /** Sessions older than the server's start-up window not loaded yet (issue #72). */
  olderRemaining?: number
  loadingOlder?: boolean
  onLoadOlder?: () => void
}) {
  const needsYou = sidebar.needsYou.length
  // The line shown in the main panel stands out by its tint, a thick accent bar and an accent name (Simon, 2026-12-09).
  const row = 'flex w-full items-start gap-2 rounded-lg px-2.5 py-2 text-left hover:bg-raised aria-[current=page]:bg-accent/15 aria-[current=page]:shadow-[inset_4px_0_0_var(--accent)]'
  const choose = (item: SidebarItem, label: string) => {
    const isCurrent = current !== null && (item.terminalId ?? item.id) === current
    const word = activityWord(item)
    const wordId = `activity-${item.id}`
    return (
      <button
        key={item.id}
        type="button"
        aria-current={isCurrent ? 'page' : undefined}
        aria-label={label}
        aria-describedby={word ? wordId : undefined}
        data-current={isCurrent ? 'true' : undefined}
        data-open={item.open ? 'true' : 'false'}
        onClick={() => onChoose(item)}
        className={row}
      >
        <span className="mt-0.5"><StateMark state={item.state} /></span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="flex min-w-0 items-center gap-1.5">
            <span className={`truncate ${isCurrent ? 'font-bold text-accent' : item.open ? 'font-semibold text-text' : 'font-medium text-muted'}`}>{item.name}</span>
            <AgentBadge agent={item.agent} />
            {item.terminalId && (
              <svg role="img" aria-label="Runs in Switchboard" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" className="shrink-0 text-accent">
                <path d="M4 7l5 5-5 5" /><path d="M12 18h8" />
              </svg>
            )}
            {word && <ActivityWord id={wordId} word={word} />}
          </span>
          <span className="flex min-w-0 gap-2 text-[12px] text-muted">
            <span className="min-w-0 flex-1 truncate">{item.label}</span>
            <span className="shrink-0">{item.age}</span>
          </span>
        </span>
      </button>
    )
  }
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

      {sidebar.inSwitchboard.length > 0 && heading('Running here')}
      {sidebar.inSwitchboard.map((item) => choose(item, `${item.agent} in ${item.name}`))}

      {sidebar.projects.map((group) => (
        <div key={group.path} className="flex flex-col gap-0.5">
          {heading(group.project)}
          {group.items.map((item) => choose(item, `${item.agent} on ${item.name} in ${group.project}`))}
        </div>
      ))}

      {(sidebar.earlier.length > 0 || olderRemaining > 0) && heading('Earlier')}
      {sidebar.earlier.map((item) => choose(item, `${item.agent} in ${item.name}`))}
      {olderRemaining > 0 && (
        <button type="button" onClick={onLoadOlder} disabled={loadingOlder}
          className="mt-1 rounded-lg px-2.5 py-2 text-left text-[12px] font-semibold text-accent hover:bg-raised disabled:opacity-50">
          {loadingOlder ? 'Loading…' : `Load older sessions (${olderRemaining} more)`}
        </button>
      )}
    </nav>
  )
}

/**
 * Whether an open agent is working or idle, said in words rather than by colour alone (WCAG 1.4.1; Simon, 2026-12-09).
 * A session waiting for Simon has its own section and mark; a closed one says nothing.
 */
function activityWord(item: SidebarItem): 'Working' | 'Idle' | null {
  if (!item.open || item.state === 'needsYou') return null
  return item.state === 'working' ? 'Working' : 'Idle'
}

/** The word, which is also the row's accessible description, as its aria-label hides the row's text. */
function ActivityWord({ id, word }: { id: string; word: 'Working' | 'Idle' }) {
  return word === 'Working'
    ? <span id={id} className="ml-auto shrink-0 rounded-md bg-working/15 px-1.5 text-[11px] font-bold text-working">Working</span>
    : <span id={id} className="ml-auto shrink-0 rounded-md border border-line px-1.5 text-[11px] font-semibold text-muted">Idle</span>
}
