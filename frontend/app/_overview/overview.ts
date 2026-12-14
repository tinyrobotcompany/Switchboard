import type { OwnedTerminal } from './terminals'
import type { Attention, AttentionKind, SessionSnapshot } from './types'

// What the overview shows (PRD UI-01, UI-02): sessions that need Simon first, the rest grouped by project.

export type CardState = 'needsYou' | 'working' | 'background' | 'finished' | 'idle'

export interface Card {
  id: string
  project: string
  agent: string
  branch: string
  state: CardState
  stateLabel: string
  attentionDetail: string | null
  activity: string
  lastMessage: string
  /** The last message is the agent's reply, not Simon's own words. */
  replied: boolean
  tokens: string
  age: string
  lastActivityAt: number
  /** Active in the last 10 minutes, so probably still open in the terminal it runs in (issue #100). */
  recentlyActive: boolean
}

/** How recently a session ran for it to count as still open where it runs (Simon, 2026-12-08). */
const ActiveMs = 10 * 60 * 1000
/**
 * A turn not finished yet is working between tool calls too, while the agent thinks or writes (Simon, 2026-12-09).
 * One quiet for longer most likely stopped without saying so, so it is idle rather than working forever.
 */
const TurnQuietMs = 2 * 60 * 1000

export interface ProjectGroup {
  project: string
  path: string
  sessions: Card[]
}

export interface Overview {
  needsYou: Card[]
  groups: ProjectGroup[]
  /** Sessions quiet for more than a day, loaded on request (issue #72): the sidebar's Earlier section. */
  earlier: Card[]
}

/** How long a session stays in the overview after its last activity; older ones are Earlier. */
const RecentMs = 24 * 60 * 60 * 1000

const attentionLabels: Record<WaitingKind, string> = {
  permissionPrompt: 'Permission requested',
  workflowLaunchPrompt: 'Workflow launch prompt waiting',
  questionToSimon: 'Question for you',
  largeWorkflowWarning: 'Large workflow warning',
  error: 'Stopped with an error',
}

export function formatAge(at: string | null, now: Date): string {
  if (at === null) return 'no activity yet'
  const seconds = Math.floor((now.getTime() - Date.parse(at)) / 1000)
  if (seconds < 1) return 'just now'
  if (seconds < 60) return `${seconds}s ago`
  if (seconds < 3600) return `${Math.floor(seconds / 60)}m ago`
  if (seconds < 86_400) return `${Math.floor(seconds / 3600)}h ago`
  return `${Math.floor(seconds / 86_400)}d ago`
}

export function formatTokens(total: number): string {
  if (total < 1000) return `${total} tokens`
  if (total < 1_000_000) return `${Math.round(total / 1000)}k tokens`
  return `${(total / 1_000_000).toFixed(1)}M tokens`
}

type WaitingKind = Exclude<AttentionKind, 'finished'>

interface Waiting {
  kind: WaitingKind
  detail: string | null
  who: string | null
}

/** What the session waits for: its own attention, else a sub-agent's; a finished turn is never waiting. */
function waitingFor(session: SessionSnapshot): Waiting | null {
  const own = waitingKind(session.attention)
  if (own) return { kind: own, detail: session.attention?.detail ?? null, who: null }
  for (const agent of session.agents) {
    const kind = waitingKind(agent.attention)
    if (kind) return { kind, detail: agent.attention?.detail ?? null, who: agent.description ?? agent.id }
  }

  return null
}

function waitingKind(attention: Attention | null): WaitingKind | null {
  return attention && attention.kind !== 'finished' ? attention.kind : null
}

export function cardFor(session: SessionSnapshot, now: Date): Card {
  const waiting = session.needsAttention ? waitingFor(session) : null
  const lastActivityAt = session.lastActivityAt === null ? 0 : Date.parse(session.lastActivityAt)
  // A turn runs from a message until attention is raised; a session with no message yet has had no turn.
  const midTurn = session.attention === null && session.lastMessage !== null
    && lastActivityAt > 0 && now.getTime() - lastActivityAt <= TurnQuietMs
  // The screen of an agent Switchboard runs shows the work its log cannot, such as a workflow still running after the
  // turn ended (Simon, 2026-12-10; ADR-0008).
  const screenWork = session.screenActivity ?? null
  const shellCount = session.backgroundShells?.length ?? 0
  const foreground = screenWork || (session.attention?.kind !== 'finished' && (session.currentTool || midTurn))
  const state: CardState = waiting
    ? 'needsYou'
    : foreground
      ? 'working'
      : shellCount > 0
        ? 'background'
        : session.attention?.kind === 'finished' ? 'finished' : 'idle'
  const detail = waiting?.detail ?? null
  // A tool still running in this turn says more than a spinner; one left over from a finished turn says nothing (Codex
  // review of #134), so the screen's line is shown instead.
  const liveTool = state !== 'finished' && session.attention?.kind !== 'finished' ? session.currentTool : null
  return {
    id: session.id,
    project: projectName(session.projectDirectory ?? ''),
    agent: session.kind === 'codex' ? 'Codex' : 'Claude Code',
    branch: session.gitBranch ?? 'no branch',
    state,
    stateLabel: waiting ? attentionLabels[waiting.kind] : plainLabels[state],
    attentionDetail: waiting?.who && detail ? `${waiting.who}: ${detail}` : detail,
    activity: state === 'background' ? `${shellCount} background ${shellCount === 1 ? 'shell' : 'shells'} · ready for your next instruction` : liveTool ? `${liveTool.name}: ${liveTool.summary}` : state === 'working' ? screenWork ?? 'Thinking…' : '—',
    lastMessage: session.lastMessage?.text ?? '',
    replied: session.lastMessage?.role === 'assistant',
    tokens: formatTokens(session.totalTokens.total),
    age: formatAge(session.lastActivityAt, now),
    lastActivityAt,
    recentlyActive: session.lastActivityAt !== null && now.getTime() - Date.parse(session.lastActivityAt) < ActiveMs,
  }
}

const plainLabels: Record<CardState, string> = { needsYou: 'Needs you', working: 'Working', background: 'Background', finished: 'Finished', idle: 'Idle' }

const mostRecentFirst = (a: Card, b: Card) => b.lastActivityAt - a.lastActivityAt

export function buildOverview(sessions: SessionSnapshot[], now: Date): Overview {
  const needsYou: Card[] = []
  const earlier: Card[] = []
  const byProject = new Map<string, ProjectGroup>()
  for (const session of sessions) {
    const card = cardFor(session, now)
    if (card.state === 'needsYou') {
      needsYou.push(card)
      continue
    }

    if (card.state !== 'background' && card.lastActivityAt > 0 && now.getTime() - card.lastActivityAt > RecentMs) {
      earlier.push(card) // Still waiting for Simon is never Earlier: it stays in Needs you.
      continue
    }

    const path = session.projectDirectory ?? ''
    const group = byProject.get(path) ?? { project: projectName(path), path, sessions: [] }
    group.sessions.push(card)
    byProject.set(path, group)
  }

  const groups = [...byProject.values()]
  groups.forEach((g) => g.sessions.sort(mostRecentFirst))
  groups.sort((a, b) => mostRecentFirst(a.sessions[0], b.sessions[0]))
  // Longest waiting first: the oldest last activity has waited longest.
  needsYou.sort((a, b) => a.lastActivityAt - b.lastActivityAt)
  earlier.sort(mostRecentFirst)
  return { needsYou, groups, earlier }
}

function projectName(path: string): string {
  return path.split('/').filter(Boolean).at(-1) ?? 'Unknown project'
}

/** One line in the sidebar: a session, or a terminal whose session is not read yet. */
export interface SidebarItem {
  id: string
  /** The project it runs in. */
  name: string
  agent: string
  /** What it asks, its last reply or what it is doing, by section. */
  label: string
  age: string
  state: CardState
  /** Its turn ended with a reply Simon has not had on screen since. */
  unread: boolean
  /** The Switchboard terminal that runs it, which a click opens. */
  terminalId: string
}

/**
 * The agents Switchboard runs, by what they need from Simon, most urgent first (Simon, 2026-12-10: "only the active
 * agent sessions should be displayed here"; agents running elsewhere stay on the overview).
 */
export interface Sidebar {
  /** A question or an approval waits for him. */
  needsYou: SidebarItem[]
  /** It stopped (finished, interrupted or silent) and waits for his next message, read or not. */
  yourTurn: SidebarItem[]
  working: SidebarItem[]
  background: SidebarItem[]
  /** Idle: nothing for over ten minutes, or never given a first message (Simon, 2026-12-10). */
  idle: SidebarItem[]
}

/** When Simon last looked at each session, by session id: the activity time it had then. */
export type Seen = Record<string, number>

/** How long a stopped agent waits as Your turn before it counts as idle (Simon, 2026-12-10: ten minutes). */
const YourTurnMs = 10 * 60 * 1000

const agentNames: Record<OwnedTerminal['agent'], string> = { claudeCode: 'Claude Code', codex: 'Codex' }

export function buildSidebar(overview: Overview, terminals: OwnedTerminal[], seen: Seen, now: Date): Sidebar {
  const cards = new Map([...overview.needsYou, ...overview.groups.flatMap((g) => g.sessions), ...overview.earlier].map((c) => [c.id, c]))
  const sidebar: Sidebar = { needsYou: [], yourTurn: [], working: [], background: [], idle: [] }
  for (const terminal of terminals) {
    const card = terminal.sessionId ? cards.get(terminal.sessionId) : undefined
    if (!card) {
      sidebar.working.push({ id: terminal.id, name: projectName(terminal.projectDirectory), agent: agentNames[terminal.agent], label: 'Starting…', age: '', state: 'working', unread: false, terminalId: terminal.id })
      continue
    }
    const reply = plainText(card.lastMessage)
    // Only an agent's reply is there to read, whether its turn finished or went silent (Codex reviews of #129, #131).
    const unread = card.replied && reply !== '' && card.lastActivityAt > (seen[card.id] ?? 0)
    // Stopped: its turn finished or was interrupted (both finished), or went silent (idle after a first message).
    const stopped = card.state === 'finished' || (card.state === 'idle' && card.lastMessage !== '')
    const recent = card.lastActivityAt > 0 && now.getTime() - card.lastActivityAt <= YourTurnMs
    const section = card.state === 'needsYou' ? 'needsYou' : card.state === 'working' ? 'working' : card.state === 'background' ? 'background'
      : stopped && recent ? 'yourTurn' : 'idle'
    const label = section === 'needsYou' ? card.attentionDetail ?? card.stateLabel
      : section === 'working' || section === 'background' ? card.activity
        : reply || card.stateLabel
    sidebar[section].push({ id: card.id, name: card.project, agent: card.agent, label, age: card.age, state: card.state, unread: section === 'yourTurn' && unread, terminalId: terminal.id })
  }
  return sidebar
}

/** A message's markdown as one plain line: no heading, emphasis, code or table marks, links as their text. */
export function plainText(markdown: string): string {
  return markdown
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/^\s{0,3}#{1,6}\s+/gm, '')
    .replace(/(\*\*|__|\`)/g, '')
    .replace(/(^|\s)[*_](\S)/g, '$1$2')
    .replace(/(\S)[*_](?=\s|$|[.,;:!?])/g, '$1')
    .replace(/^\s*\|?[-:| ]+\|?\s*$/gm, '')
    .replace(/\|/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
}
