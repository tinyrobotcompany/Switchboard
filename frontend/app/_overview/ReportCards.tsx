import { formatAge, formatTokens } from './overview'
import type { Report, SubAgentSnapshot } from './types'

/** The return format's fields (Simon's CLAUDE.md), in its order. */
const ReturnFormatFields = [
  'AGENT', 'Baseline SHA / worktree', 'PR(s)', 'Diff size vs main', 'Changes', 'Tests and evidence',
  'Unresolved findings', 'Cross-component requests', 'Risks and readiness', 'Questions for AiC',
]

/** The return format's fields a report lacks, in the format's order. */
export function missingFields(fields: Report['fields']): string[] {
  return ReturnFormatFields.filter((name) => !fields.some((field) => field.name === name))
}

/**
 * The return-format reports of a session as cards (issue #40, PRD UI-04): each named after its agent, with who wrote
 * it, when and, for a sub-agent, its tokens, and every field word for word, as plain text. The newest is open; older ones are
 * folded, so a long run of reports does not push the rest of the details away.
 */
export function ReportCards({ reports, agents, now }: {
  reports: Report[]
  agents: SubAgentSnapshot[]
  now: Date
}) {
  if (reports.length === 0) return null
  const newestFirst = [...reports].reverse()
  return (
    <section aria-labelledby="reports" className="flex flex-col gap-2.5">
      <h3 id="reports" className="m-0 text-[13px] font-bold uppercase tracking-[0.06em] text-muted">Reports ({reports.length})</h3>
      {newestFirst.map((report, index) => (
        <Card key={`${report.agentId}-${report.timestamp}-${index}`} report={report} open={index === 0}
          agent={agents.find((agent) => agent.id === report.agentId)} now={now} />
      ))}
    </section>
  )
}

function Card({ report, open, agent, now }: {
  report: Report
  open: boolean
  agent: SubAgentSnapshot | undefined
  now: Date
}) {
  const name = report.fields.find((field) => field.name === 'AGENT')?.value || 'an agent'
  const who = report.agentId === null ? 'This session' : agent?.description || report.agentId
  // A sub-agent's own tokens; the session's total is not one agent's, and is shown above the reports already.
  const tokens = agent?.tokens
  const about = [who, formatAge(report.timestamp, now), tokens && formatTokens(tokens.total)].filter(Boolean).join(' · ')
  const missing = report.partial ? missingFields(report.fields) : []
  return (
    <article aria-label={`Report from ${name}`} className="rounded-[10px] border border-line bg-surface">
      <details open={open} className="group">
        <summary className="flex cursor-pointer flex-wrap items-baseline gap-x-2.5 gap-y-1 px-3.5 py-2.5 marker:text-muted">
          <strong className="text-[15px]">{name}</strong>
          <span className="text-xs text-muted">{about}</span>
          {missing.length > 0 && (
            <span className="basis-full text-xs font-semibold text-attn">Partial: no {missing.join(', ')}</span>
          )}
        </summary>
        <dl className="m-0 flex flex-col gap-3 border-t border-line px-3.5 py-3">
          {report.fields.filter((field) => field.name !== 'AGENT').map((field, index) => (
            <div key={`${field.name}-${index}`} className="flex flex-col gap-1">
              <dt className="text-xs font-semibold text-muted">{field.name}</dt>
              <dd className="m-0 whitespace-pre-wrap break-words font-mono text-[13px]">{field.value}</dd>
            </div>
          ))}
        </dl>
      </details>
    </article>
  )
}
