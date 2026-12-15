'use client'

import { useId, useState } from 'react'
import { formatAge, formatTokens } from './overview'
import { ReportCards } from './ReportCards'
import { groupSubAgents, subAgentState, type SubAgentState } from './subAgentState'
import type { Report, SubAgentSnapshot } from './types'

const label: Record<SubAgentState, string> = { needsYou: 'Needs you', working: 'Working', idle: 'Idle', done: 'Done' }
const summaryWord: Record<SubAgentState, string> = { needsYou: 'needs you', working: 'working', idle: 'idle', done: 'completed' }
const order: SubAgentState[] = ['needsYou', 'working', 'idle', 'done']
const colour: Record<SubAgentState, string> = {
  needsYou: 'bg-attn text-attn', working: 'bg-working text-working', idle: 'bg-muted text-muted', done: 'bg-ok text-ok',
}
const actionClass = 'rounded-md border border-line px-3 py-2 text-sm font-semibold focus-visible:outline-2 focus-visible:outline-offset-2'

function counts(agents: SubAgentSnapshot[], now: Date) {
  return order.map((state) => [state, agents.filter((agent) => subAgentState(agent, now) === state).length] as const)
    .filter(([, count]) => count > 0).map(([state, count]) => `${count} ${summaryWord[state]}`)
}

/** Questions stay visible; workflow details and completed history are disclosed on demand. */
export function SubAgents({ agents, reports = [], onOpenTerminal, now = new Date() }: {
  agents: SubAgentSnapshot[]
  reports?: Report[]
  onOpenTerminal?: () => void
  now?: Date
}) {
  if (agents.length === 0) return <p className="m-0 text-muted">No sub-agents in this session yet.</p>
  const waiting = agents.filter((agent) => subAgentState(agent, now) === 'needsYou')
  const completed = agents.filter((agent) => subAgentState(agent, now) === 'done')
  const groups = groupSubAgents(agents, now)
  const rows = (items: SubAgentSnapshot[]) => (
    <ul className="m-0 flex list-none flex-col gap-1.5 p-0">
      {items.map((agent) => <Row key={agent.id} agent={agent} now={now}
        reports={reports.filter((report) => report.agentId === agent.id)} onOpenTerminal={onOpenTerminal} />)}
    </ul>
  )
  return (
    <section className="flex flex-col gap-4">
      <h3 className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">
        Sub-agents · {counts(agents, now).join(' · ')}
      </h3>
      {waiting.length > 0 && (
        <section aria-label="Needs you" className="flex flex-col gap-2">
          <h4 className="m-0 text-sm font-semibold text-attn">Needs you ({waiting.length})</h4>
          {rows(waiting)}
        </section>
      )}
      {groups.filter((group) => group.agents.some((agent) => !agent.finished)).map((group) => (
        <section key={group.key} aria-label={group.title}>
          <details className="rounded-[10px] border border-line">
            <summary className="cursor-pointer break-words px-3.5 py-2.5 text-sm font-semibold focus-visible:outline-2">
              {group.title} · {counts(group.agents, now).join(' · ')}
            </summary>
            <div className="px-3.5 pb-3">
              {rows(group.agents.filter((agent) => ['working', 'idle'].includes(subAgentState(agent, now))))}
              {group.agents.some((agent) => subAgentState(agent, now) === 'needsYou') && <p className="text-sm text-muted">Questions are shown above in Needs you.</p>}
              {group.agents.some((agent) => agent.finished) && <p className="text-sm text-muted">Finished agents are under Completed below.</p>}
            </div>
          </details>
        </section>
      ))}
      {completed.length > 0 && (
        <details className="rounded-[10px] border border-line">
          <summary className="cursor-pointer px-3.5 py-2.5 text-sm font-semibold focus-visible:outline-2">Completed ({completed.length})</summary>
          <div className="flex flex-col gap-3 px-3.5 pb-3">
            {groupSubAgents(completed, now).map((group) => (
              <div key={group.key}>
                <h4 className="mb-2 mt-0 text-sm font-semibold">{group.title}</h4>
                {rows(group.agents)}
              </div>
            ))}
          </div>
        </details>
      )}
    </section>
  )
}

function Row({ agent, now, reports, onOpenTerminal }: {
  agent: SubAgentSnapshot; now: Date; reports: Report[]; onOpenTerminal?: () => void
}) {
  const [showReports, setShowReports] = useState(false)
  const reportId = useId()
  const state = subAgentState(agent, now)
  const name = agent.description || agent.id
  const facts = [agent.agentType, agent.model, formatTokens(agent.tokens.total)].filter(Boolean).join(' · ')
  const doing = state === 'needsYou' ? agent.attention?.detail || 'Waiting for you'
    : state === 'working' && agent.currentTool ? `${agent.currentTool.name}: ${agent.currentTool.summary}`
    : state === 'idle' ? `No activity, last active ${formatAge(agent.lastActivityAt, now)}` : null
  return (
    <li className="rounded-[10px] border border-line bg-surface px-3.5 py-2.5">
      <div className="flex min-w-0 flex-wrap items-center gap-2">
        <span className={`inline-flex shrink-0 items-center gap-1.5 text-xs font-semibold ${colour[state].split(' ')[1]}`}>
          <span aria-hidden className={`size-2 rounded-full ${colour[state].split(' ')[0]}`} />{label[state]}
        </span>
        <span className="min-w-0 break-words font-semibold">{name}</span>
        {agent.workflowPhase && <span className="rounded-md border border-line px-1.5 text-[11px] text-muted">{agent.workflowPhase}</span>}
      </div>
      <div className="mt-0.5 break-words text-xs text-muted">{facts}</div>
      {doing && <div className={`mt-1 whitespace-pre-wrap break-words font-mono text-xs ${state === 'needsYou' ? 'text-attn' : 'text-text'}`}>{doing}</div>}
      {state === 'needsYou' && (
        <div className="mt-2">
          {onOpenTerminal ? <button type="button" className={actionClass} onClick={onOpenTerminal}>Open parent terminal</button>
            : <p className="m-0 text-sm text-muted">Respond in the parent session’s terminal.</p>}
        </div>
      )}
      {reports.length > 0 ? (
        <div className="mt-2">
          <button type="button" className={actionClass} aria-expanded={showReports} aria-controls={reportId}
            aria-label={`${showReports ? 'Hide' : 'View'} reports for ${name}`} onClick={() => setShowReports(!showReports)}>
            {showReports ? 'Hide reports' : `View reports (${reports.length})`}
          </button>
          <div id={reportId} className="mt-2">
            {showReports && <ReportCards reports={reports} agents={[agent]} now={now} />}
          </div>
        </div>
      ) : state === 'done' && <p className="mb-0 mt-2 text-sm text-muted">No report captured</p>}
    </li>
  )
}
