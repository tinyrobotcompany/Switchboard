import type { Attention, AttentionKind, SessionSnapshot } from './types'

// What the overview shows (PRD UI-01, UI-02): sessions that need Simon first, the rest grouped by project.

export type CardState = 'needsYou' | 'working' | 'finished' | 'idle'

export interface Card {
  id: string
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
}

export interface ProjectGroup {
  project: string
  path: string
  sessions: Card[]
}

export interface Overview {
  needsYou: Card[]
  groups: ProjectGroup[]
}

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
  const state: CardState = waiting
    ? 'needsYou'
    : session.currentTool
      ? 'working'
      : session.attention?.kind === 'finished'
        ? 'finished' // Shown in its project, not in "Needs you" (Simon, 2026-12-04).
        : 'idle'
  const detail = waiting?.detail ?? null
  return {
    id: session.id,
    agent: session.kind === 'codex' ? 'Codex' : 'Claude Code',
    branch: session.gitBranch ?? 'no branch',
    state,
    stateLabel: waiting ? attentionLabels[waiting.kind] : plainLabels[state],
    attentionDetail: waiting?.who && detail ? `${waiting.who}: ${detail}` : detail,
    activity: session.currentTool ? `${session.currentTool.name}: ${session.currentTool.summary}` : '—',
    lastMessage: session.lastMessage?.text ?? '',
    tokens: formatTokens(session.totalTokens.total),
    age: formatAge(session.lastActivityAt, now),
    lastActivityAt: session.lastActivityAt === null ? 0 : Date.parse(session.lastActivityAt),
  }
}

const plainLabels: Record<CardState, string> = { needsYou: 'Needs you', working: 'Working', finished: 'Finished', idle: 'Idle' }

const mostRecentFirst = (a: Card, b: Card) => b.lastActivityAt - a.lastActivityAt

export function buildOverview(sessions: SessionSnapshot[], now: Date): Overview {
  const needsYou: Card[] = []
  const byProject = new Map<string, ProjectGroup>()
  for (const session of sessions) {
    const card = cardFor(session, now)
    if (card.state === 'needsYou') {
      needsYou.push(card)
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
  return { needsYou, groups }
}

function projectName(path: string): string {
  return path.split('/').filter(Boolean).at(-1) ?? 'Unknown project'
}
