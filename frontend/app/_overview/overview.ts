import type { OwnedTerminal } from './terminals'
import type { Attention, AttentionKind, SessionSnapshot } from './types'

// What the overview shows (PRD UI-01, UI-02): sessions that need Simon first, the rest grouped by project.

export type CardState = 'needsYou' | 'working' | 'finished' | 'idle'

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
  const state: CardState = waiting
    ? 'needsYou'
    : session.attention?.kind === 'finished'
      ? 'finished' // Shown in its project, not in "Needs you" (Simon, 2026-12-04); never working, whatever tool was left.
      : session.currentTool || midTurn
        ? 'working'
        : 'idle'
  const detail = waiting?.detail ?? null
  return {
    id: session.id,
    project: projectName(session.projectDirectory ?? ''),
    agent: session.kind === 'codex' ? 'Codex' : 'Claude Code',
    branch: session.gitBranch ?? 'no branch',
    state,
    stateLabel: waiting ? attentionLabels[waiting.kind] : plainLabels[state],
    attentionDetail: waiting?.who && detail ? `${waiting.who}: ${detail}` : detail,
    activity: session.currentTool && state !== 'finished' ? `${session.currentTool.name}: ${session.currentTool.summary}` : state === 'working' ? 'Thinking…' : '—',
    lastMessage: session.lastMessage?.text ?? '',
    tokens: formatTokens(session.totalTokens.total),
    age: formatAge(session.lastActivityAt, now),
    lastActivityAt,
    recentlyActive: session.lastActivityAt !== null && now.getTime() - Date.parse(session.lastActivityAt) < ActiveMs,
  }
}

const plainLabels: Record<CardState, string> = { needsYou: 'Needs you', working: 'Working', finished: 'Finished', idle: 'Idle' }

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

    if (card.lastActivityAt > 0 && now.getTime() - card.lastActivityAt > RecentMs) {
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
  /** The project, or in a project's own list the branch. */
  name: string
  agent: string
  label: string
  age: string
  state: CardState
  /** The Switchboard terminal that runs it, which a click opens; null for a session running elsewhere. */
  terminalId: string | null
  /** Still open: Switchboard runs it, it is working, or it was active in the last 10 minutes (Simon, 2026-12-09). */
  open: boolean
}

export interface Sidebar {
  /** Every agent working right now, first and only here (Simon, 2026-12-09). */
  working: SidebarItem[]
  needsYou: SidebarItem[]
  inSwitchboard: SidebarItem[]
  projects: { project: string; path: string; items: SidebarItem[] }[]
  /** Sessions quiet for more than a day, newest first, by project name. */
  earlier: SidebarItem[]
}

const agentNames: Record<OwnedTerminal['agent'], string> = { claudeCode: 'Claude Code', codex: 'Codex' }

/**
 * The session sidebar (Simon's review, point 6): every session once, those that need Simon first, then those
 * Switchboard runs, then the rest by project as in the overview.
 */
export function buildSidebar(overview: Overview, terminals: OwnedTerminal[]): Sidebar {
  const terminalOf = new Map(terminals.flatMap((t) => (t.sessionId ? [[t.sessionId, t.id] as const] : [])))
  const cards = new Map([...overview.groups.flatMap((g) => g.sessions), ...overview.earlier].map((c) => [c.id, c]))
  const item = (card: Card, name: string): SidebarItem => ({
    id: card.id,
    name,
    agent: card.agent,
    label: card.state === 'working' ? card.activity : card.state === 'needsYou' ? card.stateLabel : plainText(card.lastMessage) || card.stateLabel,
    age: card.age,
    state: card.state,
    terminalId: terminalOf.get(card.id) ?? null,
    open: terminalOf.has(card.id) || card.recentlyActive || card.state === 'working', // Working is always open.
  })
  const needsYouIds = new Set(overview.needsYou.map((c) => c.id))
  const inSwitchboard = terminals
    .filter((t) => !(t.sessionId && needsYouIds.has(t.sessionId)))
    .map((t): SidebarItem => {
      const card = t.sessionId ? cards.get(t.sessionId) : undefined
      return card
        ? item(card, card.project)
        : { id: t.id, name: projectName(t.projectDirectory), agent: agentNames[t.agent], label: 'Starting…', age: '', state: 'working', terminalId: t.id, open: true }
    })
  const shown = new Set(inSwitchboard.map((i) => i.id))
  const projects = overview.groups
    .map((g) => ({ project: g.project, path: g.path, items: g.sessions.filter((c) => !shown.has(c.id)).map((c) => item(c, c.branch)) }))
  const earlier = overview.earlier.filter((c) => !shown.has(c.id)).map((c) => item(c, c.project))
  // Working agents leave their section for Working, named by project wherever they came from.
  const working = [
    ...inSwitchboard.filter(isWorking),
    ...overview.groups.flatMap((g) => g.sessions.filter((c) => !shown.has(c.id) && c.state === 'working').map((c) => item(c, c.project))),
    ...earlier.filter(isWorking),
  ]
  const rest = (items: SidebarItem[]) => items.filter((i) => !isWorking(i))
  return {
    working,
    needsYou: overview.needsYou.map((c) => item(c, c.project)),
    inSwitchboard: rest(inSwitchboard),
    projects: projects.map((g) => ({ ...g, items: rest(g.items) })).filter((g) => g.items.length > 0),
    earlier: rest(earlier),
  }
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

const isWorking = (item: SidebarItem) => item.state === 'working'
