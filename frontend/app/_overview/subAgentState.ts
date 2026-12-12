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

export interface SubAgentGroup {
  key: string
  /** "Workflow skill-audit" for a workflow run, "Sub-agents" for those of the Agent tool. */
  title: string
  agents: SubAgentSnapshot[]
}

const active = (state: SubAgentState) => state === 'needsYou' || state === 'working'

/**
 * One group per workflow run, and one for the Agent tool's sub-agents, each in start order. Groups with work going
 * on come first, then the most recently active.
 */
export function groupSubAgents(agents: SubAgentSnapshot[], now = new Date()): SubAgentGroup[] {
  const groups = new Map<string, SubAgentGroup>()
  for (const agent of agents) {
    const key = agent.workflowRunId ?? ''
    const group = groups.get(key) ?? {
      key,
      title: agent.workflowRunId === null ? 'Sub-agents' : `Workflow ${agent.workflowName ?? agent.workflowRunId}`,
      agents: [],
    }
    group.agents.push(agent)
    groups.set(key, group)
  }

  const busy = (group: SubAgentGroup) => group.agents.some((agent) => active(subAgentState(agent, now)))
  const latest = (group: SubAgentGroup) =>
    Math.max(...group.agents.map((agent) => (agent.lastActivityAt === null ? 0 : Date.parse(agent.lastActivityAt))))
  return [...groups.values()].sort((a, b) => Number(busy(b)) - Number(busy(a)) || latest(b) - latest(a))
}
