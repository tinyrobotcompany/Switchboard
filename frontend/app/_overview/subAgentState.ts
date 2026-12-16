import type { SubAgentSnapshot } from './types'

/** What a sub-agent is doing, in the sidebar's words (issue #30). */
export type SubAgentState = 'needsYou' | 'working' | 'idle' | 'done'

// Silent this long without having finished: it is not shown as working (the sidebar's Idle, 2026-12-10).
const IdleAfterMs = 10 * 60_000

export function subAgentState(agent: SubAgentSnapshot, now: Date): SubAgentState {
  if (agent.finished) return 'done'
  if (agent.attention && agent.attention.kind !== 'finished') return 'needsYou'
  if (agent.currentTool) return 'working'
  const last = agent.lastActivityAt === null ? Number.NaN : Date.parse(agent.lastActivityAt)
  return now.getTime() - last <= IdleAfterMs ? 'working' : 'idle'
}
