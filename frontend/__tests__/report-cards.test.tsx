import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, test } from 'vitest'
import { ReportCards, missingFields } from '../app/_overview/ReportCards'
import type { Report, SubAgentSnapshot, TokenUsage } from '../app/_overview/types'

const now = new Date('2026-12-14T10:00:00Z')
const tokens = (total: number): TokenUsage => ({ input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total })
const AllFields = [
  'AGENT', 'Baseline SHA / worktree', 'PR(s)', 'Diff size vs main', 'Changes', 'Tests and evidence',
  'Unresolved findings', 'Cross-component requests', 'Risks and readiness', 'Questions for AiC',
]

function report(overrides: Partial<Report> = {}, values: Record<string, string> = {}): Report {
  return {
    agentId: 'a1',
    timestamp: '2026-12-14T09:58:00Z',
    fields: AllFields.map((name) => ({ name, value: values[name] ?? `${name} value` })),
    partial: false,
    ...overrides,
  }
}

const agent: SubAgentSnapshot = {
  id: 'a1', description: 'Build the parser', agentType: 'general-purpose', model: 'claude-opus-5-5',
  workflowRunId: null, workflowPhase: null, workflowName: null, startedAt: null, lastActivityAt: null,
  tokens: tokens(48_200), currentTool: null, lastMessage: null, attention: null, finished: true,
}

afterEach(cleanup)

describe('report cards (issue #40, PRD UI-04)', () => {
  test('a report is a card named after its agent, with every field in order, word for word', () => {
    const changes = '- Added the parser\n  - kept **every** field `word for word`\n- <b>not</b> markup'
    render(<ReportCards reports={[report({}, { AGENT: 'tests', Changes: changes })]} agents={[agent]} now={now} />)

    const card = screen.getByRole('article', { name: 'Report from tests' })
    const names = within(card).getAllByRole('term').map((term) => term.textContent)
    expect(names).toEqual(AllFields.slice(1)) // AGENT names the card.
    const value = within(card).getAllByRole('definition')[3]
    expect(value.textContent).toBe(changes) // Not rendered as Markdown or HTML.
    expect(value.className).toContain('whitespace-pre-wrap')
  })

  test("it says which agent wrote it, when, and that agent's tokens", () => {
    render(<ReportCards reports={[report({}, { AGENT: 'tests' })]} agents={[agent]} now={now} />)
    const card = screen.getByRole('article', { name: 'Report from tests' })
    expect(within(card).getByText('Build the parser · 2m ago · 48k tokens')).toBeDefined()
  })

  test("a report the session itself wrote has no token figure: the session's total is not that agent's", () => {
    render(<ReportCards reports={[report({ agentId: null }, { AGENT: 'AiC' })]} agents={[]} now={now} />)
    expect(screen.getByText('This session · 2m ago')).toBeDefined()
  })

  test('a partial report says which fields it lacks, and shows only what it has', () => {
    const fields = [{ name: 'AGENT', value: 'docs' }, { name: 'Changes', value: 'README' }, { name: 'Risks and readiness', value: 'ready' }]
    render(<ReportCards reports={[report({ fields, partial: true })]} agents={[agent]} now={now} />)

    const card = screen.getByRole('article', { name: 'Report from docs' })
    expect(within(card).getByText(/^Partial: no /).textContent).toBe(
      'Partial: no Baseline SHA / worktree, PR(s), Diff size vs main, Tests and evidence, Unresolved findings, Cross-component requests, Questions for AiC')
    expect(within(card).getAllByRole('term').map((term) => term.textContent)).toEqual(['Changes', 'Risks and readiness'])
  })

  test('the newest report comes first and is open; older ones are folded until opened', () => {
    const older = report({ timestamp: '2026-12-14T08:00:00Z' }, { AGENT: 'first' })
    const newer = report({ timestamp: '2026-12-14T09:00:00Z' }, { AGENT: 'second' })
    render(<ReportCards reports={[older, newer]} agents={[agent]} now={now} />)

    const cards = screen.getAllByRole('article')
    expect(cards.map((card) => card.getAttribute('aria-label'))).toEqual(['Report from second', 'Report from first'])
    expect(cards.map((card) => card.querySelector('details')?.open)).toEqual([true, false])
    expect(screen.getByRole('heading', { name: 'Reports (2)' })).toBeDefined()
  })

  test('a report without a time says nothing about when (Codex review of #159)', () => {
    render(<ReportCards reports={[report({ agentId: null, timestamp: null }, { AGENT: 'AiC' })]} agents={[]} now={now} />)
    expect(screen.getByText('This session')).toBeDefined()
  })

  test('a card Simon opened stays open when a new report arrives, which opens as the newest (Codex review of #159)', () => {
    const first = report({ timestamp: '2026-12-14T08:00:00Z' }, { AGENT: 'first' })
    const second = report({ timestamp: '2026-12-14T09:00:00Z' }, { AGENT: 'second' })
    const third = report({ timestamp: '2026-12-14T09:30:00Z' }, { AGENT: 'third' })
    const { rerender } = render(<ReportCards reports={[first, second]} agents={[agent]} now={now} />)
    const opened = (name: string) => screen.getByRole('article', { name: `Report from ${name}` }).querySelector('details')!

    opened('first').open = true
    fireEvent(opened('first'), new Event('toggle'))
    rerender(<ReportCards reports={[first, second, third]} agents={[agent]} now={now} />)

    expect([opened('third').open, opened('second').open, opened('first').open]).toEqual([true, true, true])
  })

  test('nothing is shown without reports', () => {
    const { container } = render(<ReportCards reports={[]} agents={[]} now={now} />)
    expect(container.textContent).toBe('')
  })

  test('the missing fields are those of the return format the report lacks', () => {
    expect(missingFields([{ name: 'AGENT', value: 'x' }, ...AllFields.slice(2).map((name) => ({ name, value: '' }))])).toEqual(['Baseline SHA / worktree'])
  })
})
