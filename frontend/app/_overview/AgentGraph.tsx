'use client'

import { useId, useRef, useState } from 'react'
import { formatAge, formatTokens } from './overview'
import { ReportCards } from './ReportCards'
import { subAgentState } from './subAgentState'
import type { Report, SubAgentSnapshot } from './types'

/** A live tree of the parent session's active agents. Inspection never sends input to an agent. */
export function AgentGraph({ agents, reports = [], parentLabel = 'Claude Code', now = new Date() }: {
  agents: SubAgentSnapshot[]
  reports?: Report[]
  parentLabel?: string
  now?: Date
}) {
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const root = useRef<HTMLElement>(null)
  const detailId = useId()
  const active = agents.filter((agent) => {
    const state = subAgentState(agent, now)
    return state === 'working' || state === 'needsYou'
  })
  const selected = active.find((agent) => agent.id === selectedId)
  // Clear a departed node rather than reopening an old selection if it becomes active again.
  if (selectedId !== null && !selected) setSelectedId(null)

  function closeDetails() {
    root.current?.querySelector<HTMLButtonElement>('button[aria-pressed="true"]')?.focus()
    setSelectedId(null)
  }

  if (active.length === 0) return null
  return (
    <section ref={root} aria-label="Active agent graph"
      onKeyDown={(event) => { if (event.key === 'Escape' && selected) { event.stopPropagation(); closeDetails() } }}
      className="@container max-h-[45vh] shrink-0 overflow-y-auto border-b border-line bg-surface px-4 py-3">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="m-0 text-[13px] font-semibold">Active agents</h3>
        <span aria-live="polite" className="text-xs text-muted">{active.length} active {active.length === 1 ? 'agent' : 'agents'}</span>
      </div>
      <div className={`mt-3 grid gap-4 ${selected ? '@xl:grid-cols-2' : ''}`}>
        <div className="min-w-0">
          <div className="w-fit rounded-lg border border-claude/60 bg-raised px-3 py-2 text-sm font-semibold">
            {parentLabel}<span className="block text-xs font-normal text-muted">Agent in Chief</span>
          </div>
          <ul aria-label="Agents managed by the AiC" className="mb-0 ml-5 mt-0 list-none border-l border-line p-0 pl-5">
            {active.map((agent, index) => {
              const waiting = subAgentState(agent, now) === 'needsYou'
              const name = agent.description || agent.id
              const statusId = `${detailId}-status-${index}`
              return (
                <li key={agent.id} className="relative pt-2 before:absolute before:-left-5 before:top-6 before:w-5 before:border-t before:border-line">
                  <button type="button" aria-label={`Inspect ${name}`} aria-describedby={statusId}
                    aria-pressed={selectedId === agent.id} aria-controls={detailId}
                    onClick={() => setSelectedId(agent.id)}
                    className={`flex w-full min-w-0 flex-wrap items-center justify-between gap-2 rounded-lg border px-3 py-2 text-left text-[13px] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent ${selectedId === agent.id ? 'border-accent bg-accent/10' : 'border-line bg-bg hover:bg-raised'}`}>
                    <span className="min-w-0 flex-1 font-semibold [overflow-wrap:anywhere]">{name}</span>
                    <span id={statusId} className={`inline-flex items-center gap-1.5 text-xs ${waiting ? 'text-attn' : 'text-working'}`}>
                      <span aria-hidden className={`size-1.5 rounded-full ${waiting ? 'bg-attn' : 'bg-working'}`} />
                      {waiting ? 'Waiting' : 'Working'}
                    </span>
                  </button>
                </li>
              )
            })}
          </ul>
        </div>
        {selected && <AgentDetails key={selected.id} id={detailId} agent={selected} now={now}
          reports={reports.filter((report) => report.agentId === selected.id)} onClose={closeDetails} />}
      </div>
    </section>
  )
}

function AgentDetails({ id, agent, reports, now, onClose }: {
  id: string; agent: SubAgentSnapshot; reports: Report[]; now: Date; onClose: () => void
}) {
  const blocker = agent.attention && agent.attention.kind !== 'finished' ? agent.attention : null
  const workflow = [agent.workflowName || agent.workflowRunId, agent.workflowPhase].filter(Boolean).join(' · ')
  return (
    <section id={id} aria-label={`Agent details: ${agent.description || agent.id}`}
      className="min-w-0 rounded-lg border border-line bg-bg p-3 [overflow-wrap:anywhere]">
      <div className="flex items-start justify-between gap-3">
        <h4 className="m-0 min-w-0 text-sm font-semibold">{agent.description || agent.id}</h4>
        <button type="button" aria-label="Close agent details" onClick={onClose}
          className="shrink-0 rounded-md border border-line px-2 py-1 text-xs text-muted hover:bg-raised focus-visible:outline-2 focus-visible:outline-accent">Close</button>
      </div>
      {!agent.description && <p className="mb-0 mt-2 text-sm text-muted">Task description not reported.</p>}
      {workflow && <p className="mb-0 mt-1 text-xs text-muted">{workflow}</p>}
      {blocker && <div className="mt-3 rounded-md border border-attn/40 bg-attn/10 p-2 text-sm">
        <h5 className="m-0 text-xs font-semibold text-attn">Reported blocker</h5>
        <p className="mb-0 mt-1 whitespace-pre-wrap">{blocker.detail || 'Waiting for the parent session.'}</p>
        <p className="mb-0 mt-2 text-xs text-muted">The parent agent manages this task.</p>
      </div>}
      {agent.currentTool && <div className="mt-3">
        <h5 className="m-0 text-xs font-semibold text-muted">Doing now</h5>
        <p className="mb-0 mt-1 whitespace-pre-wrap font-mono text-xs">{agent.currentTool.name}: {agent.currentTool.summary}</p>
      </div>}
      {agent.lastMessage && <div className="mt-3">
        <h5 className="m-0 text-xs font-semibold text-muted">{agent.lastMessage.role === 'user' ? 'Latest instruction' : 'Latest update'}</h5>
        <p className="mb-0 mt-1 whitespace-pre-wrap text-sm">{agent.lastMessage.text}</p>
      </div>}
      {!agent.currentTool && !agent.lastMessage && !blocker && <p className="mb-0 mt-3 text-sm text-muted">No activity details reported yet.</p>}
      <div className="mt-3 flex flex-wrap gap-x-3 gap-y-1 border-t border-line pt-2 text-xs text-muted">
        {agent.agentType && <span>{agent.agentType}</span>}{agent.model && <span>{agent.model}</span>}
        <span>{formatTokens(agent.tokens.total)}</span>
        {agent.startedAt && <span>Started {formatAge(agent.startedAt, now)}</span>}
        <span>Last activity {formatAge(agent.lastActivityAt, now)}</span>
      </div>
      {reports.length > 0 && <details className="mt-3 text-sm">
        <summary className="cursor-pointer py-1 font-semibold">Captured reports ({reports.length})</summary>
        <div className="mt-2"><ReportCards reports={reports} agents={[agent]} now={now} /></div>
      </details>}
    </section>
  )
}
