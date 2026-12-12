'use client'

import { formatAge, formatTokens } from './overview'
import { groupSubAgents, subAgentState, type SubAgentState } from './subAgentState'
import type { SubAgentSnapshot } from './types'

const label: Record<SubAgentState, string> = { needsYou: 'Needs you', working: 'Working', idle: 'Idle', done: 'Done' }
const summaryWord: Record<SubAgentState, string> = { needsYou: 'needs you', working: 'working', idle: 'idle', done: 'done' }
const order: SubAgentState[] = ['needsYou', 'working', 'idle', 'done']
const colour: Record<SubAgentState, string> = {
  needsYou: 'bg-attn text-attn',
  working: 'bg-working text-working',
  idle: 'bg-muted text-muted',
  done: 'bg-ok text-ok',
}

/**
 * The sub-agents of a Claude session and the workflow runs they belong to (issue #30): what each one is doing now,
 * read from its own log, so the work Claude Code shows under "↓ to manage" and in /workflows is visible here too.
 */
export function SubAgents({ agents, now = new Date() }: { agents: SubAgentSnapshot[]; now?: Date }) {
  if (agents.length === 0) return <p className="m-0 text-muted">No sub-agents in this session yet.</p>

  const counts = order
    .map((state) => [state, agents.filter((agent) => subAgentState(agent, now) === state).length] as const)
    .filter(([, count]) => count > 0)
    .map(([state, count]) => `${count} ${summaryWord[state]}`)
  return (
    <section className="flex flex-col gap-4">
      <h3 className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">
        <span className="sr-only">Sub-agents: {counts.join(', ')}</span>
        <span aria-hidden>Sub-agents · {counts.join(' · ')}</span>
      </h3>
      {groupSubAgents(agents, now).map((group) => (
        <section key={group.key} aria-label={group.title} className="flex flex-col gap-2">
          <h4 className="m-0 text-sm font-semibold">{group.title} <span className="font-normal text-muted">({group.agents.length})</span></h4>
          <ul className="m-0 flex list-none flex-col gap-1.5 p-0">
            {group.agents.map((agent) => <Row key={agent.id} agent={agent} now={now} />)}
          </ul>
        </section>
      ))}
    </section>
  )
}

function Row({ agent, now }: { agent: SubAgentSnapshot; now: Date }) {
  const state = subAgentState(agent, now)
  const facts = [agent.agentType, agent.model, formatTokens(agent.tokens.total)].filter(Boolean).join(' · ')
  const doing =
    state === 'needsYou' ? agent.attention?.detail ?? 'Waiting for you'
    : state === 'working' && agent.currentTool ? `${agent.currentTool.name}: ${agent.currentTool.summary}`
    : state === 'idle' ? `No activity, last active ${formatAge(agent.lastActivityAt, now)}`
    : null
  return (
    <li className="rounded-[10px] border border-line bg-surface px-3.5 py-2.5">
      <div className="flex min-w-0 items-center gap-2">
        <span className={`inline-flex shrink-0 items-center gap-1.5 text-xs font-semibold ${colour[state].split(' ')[1]}`}>
          <span aria-hidden className={`size-2 rounded-full ${colour[state].split(' ')[0]}`} />
          {label[state]}
        </span>
        <span className="min-w-0 truncate font-semibold">{agent.description || agent.id}</span>
        {agent.workflowPhase && (
          <span className="shrink-0 rounded-md border border-line px-1.5 text-[11px] text-muted">{agent.workflowPhase}</span>
        )}
      </div>
      <div className="mt-0.5 text-xs text-muted">{facts}</div>
      {doing && (
        <div className={`mt-1 truncate font-mono text-xs ${state === 'needsYou' ? 'text-attn' : 'text-text'}`}>{doing}</div>
      )}
    </li>
  )
}
