import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test } from 'vitest'
import { AgentGraph } from '../app/_overview/AgentGraph'
import type { SubAgentSnapshot } from '../app/_overview/types'

const now = new Date('2026-12-15T12:00:00Z')
const ago = (minutes: number) => new Date(now.getTime() - minutes * 60_000).toISOString()
const agent = (overrides: Partial<SubAgentSnapshot> = {}): SubAgentSnapshot => ({
  id: 'a1', description: 'Review changes', agentType: 'reviewer', model: 'Claude',
  workflowRunId: 'run-1', workflowName: 'Audit', workflowPhase: 'Review',
  startedAt: ago(3), lastActivityAt: ago(1),
  tokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 12400 },
  currentTool: null, lastMessage: null, attention: null, finished: false, ...overrides,
})
afterEach(cleanup)

test.each([
  ['recent activity', {}, true],
  ['long-running tool', { lastActivityAt: ago(60), currentTool: { name: 'Bash', summary: 'tests' } }, true],
  ['waiting', { lastActivityAt: ago(60), attention: { kind: 'questionToSimon', detail: 'Scope?' } }, true],
  ['error', { attention: { kind: 'error', detail: 'Build failed' } }, true],
  ['finished despite old tool and question', { finished: true, currentTool: { name: 'Bash', summary: 'tests' }, attention: { kind: 'permissionPrompt', detail: 'Approve?' } }, false],
  ['idle', { lastActivityAt: ago(11) }, false],
  ['unknown activity', { lastActivityAt: null }, false],
] as const)('shows the graph only for active work: %s', (_, overrides, visible) => {
  const { container } = render(<AgentGraph agents={[agent(overrides)]} now={now} />)
  expect(screen.queryByRole('region', { name: 'Active agent graph' }) !== null).toBe(visible)
  if (!visible) expect(container.innerHTML).toBe('')
})

test('has no empty graph or history when there are no agents', () => {
  const { container } = render(<AgentGraph agents={[]} now={now} />)
  expect(container.innerHTML).toBe('')
})

test('connects active agents to the AiC and hides idle and completed work', () => {
  render(<AgentGraph now={now} agents={[
    agent(), agent({ id: 'wait', description: 'Run tests', attention: { kind: 'error', detail: 'Build failed' } }),
    agent({ id: 'done', description: 'Finished task', finished: true }),
    agent({ id: 'idle', description: 'Old task', lastActivityAt: ago(90) }),
  ]} />)
  const graph = screen.getByRole('region', { name: 'Active agent graph' })
  expect(within(graph).getByText('Agent in Chief')).toBeTruthy()
  expect(within(graph).getByText('2 active agents')).toBeTruthy()
  expect(within(graph).getByRole('button', { name: 'Inspect Review changes' })).toBeTruthy()
  expect(within(graph).getByRole('button', { name: 'Inspect Run tests' }).textContent).toContain('Waiting')
  expect(screen.queryByText('Finished task')).toBeNull()
  expect(screen.queryByText('Old task')).toBeNull()
  expect(screen.queryByRole('region', { name: /Agent details:/ })).toBeNull()
})

test('clicking a node shows its task, live activity, latest update, workflow, tokens and timings', () => {
  render(<AgentGraph now={now} agents={[agent({ currentTool: { name: 'Read', summary: 'frontend/app/page.tsx' }, lastMessage: { role: 'assistant', text: 'Checking keyboard navigation.' } })]} />)
  const node = screen.getByRole('button', { name: 'Inspect Review changes' })
  fireEvent.click(node)
  const detail = screen.getByRole('region', { name: 'Agent details: Review changes' })
  expect(node.getAttribute('aria-pressed')).toBe('true')
  for (const text of ['Review changes', 'Read: frontend/app/page.tsx', 'Checking keyboard navigation.', 'Audit · Review', 'Claude', '12k tokens', 'Started 3m ago', 'Last activity 1m ago']) {
    expect(within(detail).getByText(text)).toBeTruthy()
  }
  expect(node.getAttribute('aria-controls')).toBe(detail.id)
})

test.each(['user', 'assistant'] as const)('labels the latest %s message honestly', (role) => {
  render(<AgentGraph now={now} agents={[agent({ lastMessage: { role, text: 'Message from the log' } })]} />)
  fireEvent.click(screen.getByRole('button', { name: 'Inspect Review changes' }))
  expect(screen.getByText(role === 'user' ? 'Latest instruction' : 'Latest update')).toBeTruthy()
})

test('shows the reported blocker without offering to direct the sub-agent', () => {
  render(<AgentGraph now={now} agents={[agent({ attention: { kind: 'questionToSimon', detail: 'Need the API contract' } })]} />)
  fireEvent.click(screen.getByRole('button', { name: 'Inspect Review changes' }))
  expect(screen.getByText('Need the API contract')).toBeTruthy()
  expect(screen.getByText('The parent agent manages this task.')).toBeTruthy()
  expect(screen.queryByRole('textbox')).toBeNull()
})

test('uses honest fallbacks when task and activity metadata are unavailable', () => {
  render(<AgentGraph now={now} agents={[agent({ description: null, model: null, agentType: null, workflowName: null, workflowRunId: null, workflowPhase: null, startedAt: null })]} />)
  fireEvent.click(screen.getByRole('button', { name: 'Inspect a1' }))
  expect(screen.getByText('Task description not reported.')).toBeTruthy()
  expect(screen.getByText('No activity details reported yet.')).toBeTruthy()
})

test.each(['finished', 'idle'] as const)('updates the selection live and clears it when the agent becomes %s', (end) => {
  const other = agent({ id: 'b', description: 'Run tests' })
  const { rerender } = render(<AgentGraph now={now} agents={[agent(), other]} />)
  fireEvent.click(screen.getByRole('button', { name: 'Inspect Review changes' }))
  rerender(<AgentGraph now={now} agents={[agent({ currentTool: { name: 'Bash', summary: 'npm test' } }), other]} />)
  expect(screen.getByText('Bash: npm test')).toBeTruthy()
  rerender(<AgentGraph now={now} agents={[agent(end === 'finished' ? { finished: true } : { lastActivityAt: ago(11) }), other]} />)
  expect(screen.queryByRole('region', { name: /Agent details:/ })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Inspect Review changes' })).toBeNull()
  rerender(<AgentGraph now={now} agents={[agent(), other]} />)
  expect(screen.queryByRole('region', { name: /Agent details:/ })).toBeNull()
  rerender(<AgentGraph now={now} agents={[agent({ finished: true })]} />)
  expect(screen.queryByRole('region', { name: 'Active agent graph' })).toBeNull()
})

test.each(['button', 'Escape'] as const)('closes the inspector with %s and restores focus to its node', (method) => {
  render(<AgentGraph now={now} agents={[agent()]} />)
  const node = screen.getByRole('button', { name: 'Inspect Review changes' })
  fireEvent.click(node)
  const close = screen.getByRole('button', { name: 'Close agent details' })
  close.focus()
  if (method === 'button') fireEvent.click(close)
  else fireEvent.keyDown(close, { key: 'Escape' })
  expect(screen.queryByRole('region', { name: /Agent details:/ })).toBeNull()
  expect(document.activeElement).toBe(node)
})

test('shows only the selected agent reports and keeps two sessions independent', () => {
  const reports = [
    { agentId: 'a1', timestamp: null, partial: false, fields: [{ name: 'AGENT', value: 'Review result' }] },
    { agentId: 'other', timestamp: null, partial: false, fields: [{ name: 'AGENT', value: 'Unrelated report' }] },
  ]
  render(<><AgentGraph now={now} agents={[agent()]} reports={reports} /><AgentGraph now={now} agents={[agent()]} reports={reports} /></>)
  const nodes = screen.getAllByRole('button', { name: 'Inspect Review changes' })
  expect(nodes[0].getAttribute('aria-controls')).not.toBe(nodes[1].getAttribute('aria-controls'))
  fireEvent.click(nodes[0])
  expect(screen.getAllByRole('region', { name: /Agent details:/ })).toHaveLength(1)
  expect(screen.getByText('Review result')).toBeTruthy()
  expect(screen.queryByText('Unrelated report')).toBeNull()
  expect(nodes[1].getAttribute('aria-pressed')).toBe('false')
})
