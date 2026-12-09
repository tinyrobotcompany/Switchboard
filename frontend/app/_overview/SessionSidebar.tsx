import { AgentBadge, StateMark } from './Cards'
import type { Sidebar, SidebarItem } from './overview'

/**
 * The session sidebar (Simon's review, point 6): the overview, then every session: the agents working now first, then
 * those that need Simon, then those Switchboard runs, then the rest by project (Simon, 2026-12-09: "way more stronger"). A session Switchboard runs opens its live terminal; any other opens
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
  // The line shown in the main panel is solid accent with dark text, which nothing else in the panel looks like; a
  // working line is tinted blue with a light running along it; an idle line is plain (Simon, 2026-12-09).
  // shrink-0: in a list longer than the panel, the column would otherwise squeeze each line and clip its second line.
  const row = 'relative flex w-full shrink-0 items-start gap-2 overflow-hidden rounded-lg px-2.5 py-2 text-left'
  const look = (isCurrent: boolean, working: boolean) =>
    isCurrent ? 'bg-accent text-bg' : working ? 'bg-working/15 shadow-[inset_4px_0_0_var(--working)] hover:bg-working/25' : 'hover:bg-raised'
  const choose = (item: SidebarItem, label: string) => {
    const isCurrent = current !== null && (item.terminalId ?? item.id) === current
    const working = item.state === 'working'
    const word = activityWord(item)
    const wordId = `activity-${item.id}`
    const quiet = isCurrent ? 'text-bg/80' : 'text-muted'
    return (
      <button
        key={item.id}
        type="button"
        aria-current={isCurrent ? 'page' : undefined}
        aria-label={label}
        aria-describedby={word ? wordId : undefined}
        data-current={isCurrent ? 'true' : undefined}
        data-open={item.open ? 'true' : 'false'}
        data-working={working ? 'true' : undefined}
        onClick={() => onChoose(item)}
        className={`${row} ${look(isCurrent, working)}`}
      >
        {/* Only working and waiting have a mark: a tick on finished turns read as a second, different signal. */}
        <span className="flex h-5 w-[18px] shrink-0 items-center justify-center">
          {(working || item.state === 'needsYou') && <StateMark state={item.state} />}
        </span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="flex h-5 min-w-0 items-center gap-1.5">
            <span className={`min-w-0 truncate leading-5 ${isCurrent ? 'font-bold' : item.open ? 'font-semibold text-text' : 'font-medium text-muted'}`}>{item.name}</span>
            <AgentBadge agent={item.agent} compact />
            {item.terminalId && (
              <svg role="img" aria-label="Runs in Switchboard" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" className={`shrink-0 ${isCurrent ? '' : 'text-accent'}`}>
                <path d="M4 7l5 5-5 5" /><path d="M12 18h8" />
              </svg>
            )}
            {word === 'Working' && (
              // Its section's heading, the tint, the bar and the spinner already show it: the word is for screen readers.
              <span id={wordId} className="sr-only">Working</span>
            )}
          </span>
          <span className={`flex min-w-0 gap-2 text-[12px] leading-4 ${quiet}`}>
            <span className="min-w-0 flex-1 truncate">{item.label}</span>
            {word === 'Idle'
              ? <span id={wordId} className="shrink-0">Idle · {item.age}</span>
              : <span className="shrink-0">{item.age}</span>}
          </span>
        </span>
        {working && (
          <span data-motion="sweep" aria-hidden="true"
            className="absolute inset-x-0 bottom-0 h-0.5 bg-[linear-gradient(90deg,transparent_35%,var(--working)_50%,transparent_65%)] bg-size-[250%_100%] motion-safe:animate-sweep motion-reduce:hidden" />
        )}
      </button>
    )
  }
  const heading = (text: string, colour = 'text-muted') => (
    <h2 className={`m-0 mt-4 mb-1 px-2.5 text-[11px] font-bold uppercase tracking-[0.07em] ${colour}`}>{text}</h2>
  )

  return (
    <nav aria-label="Sessions" className="flex w-72 shrink-0 flex-col gap-0.5 overflow-y-auto border-r border-line bg-surface px-2.5 py-3 text-[13px]">
      <button type="button" aria-current={current === null ? 'page' : undefined} onClick={onOverview}
        className={`${row} ${look(current === null, false)} items-center font-semibold`}>
        <span className="flex-1">Overview</span>
        {needsYou > 0 && (
          <>
            <span className="sr-only">, {needsYou} needs you</span>
            <span className="rounded-md bg-attn-tint px-1.5 text-xs font-bold text-attn" aria-hidden="true">{needsYou}</span>
          </>
        )}
      </button>

      {sidebar.working.length > 0 && heading(`Working · ${sidebar.working.length}`, 'text-working')}
      {sidebar.working.map((item) => choose(item, `${item.agent} in ${item.name}`))}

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
          className="mt-1 shrink-0 rounded-lg px-2.5 py-2 text-left text-[12px] font-semibold text-accent hover:bg-raised disabled:opacity-50">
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

