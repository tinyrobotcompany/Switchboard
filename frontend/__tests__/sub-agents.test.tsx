import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, test } from 'vitest'
import { SubAgents } from '../app/_overview/SubAgents'
import { groupSubAgents, subAgentState } from '../app/_overview/subAgentState'
import type { SubAgentSnapshot } from '../app/_overview/types'

const now = new Date('2026-12-12T15:00:00Z')
const minutesAgo = (minutes: number) => new Date(now.getTime() - minutes * 60_000).toISOString()

function agent(overrides: Partial<SubAgentSnapshot> = {}): SubAgentSnapshot {
  return {
    id: 'a1', description: 'Read the docs', agentType: 'web-fetch', model: 'claude-haiku-5-5',
    workflowRunId: null, workflowPhase: null, workflowName: null,
    startedAt: minutesAgo(3), lastActivityAt: minutesAgo(1),
    tokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 12_400 },
    currentTool: null, lastMessage: null, attention: null, finished: false,
    ...overrides,
  }
}

afterEach(cleanup)

describe('what each sub-agent is doing (issue #30)', () => {
  test('one waiting for an approval needs you, even while a tool is open', () => {
    expect(subAgentState(agent({ attention: { kind: 'permissionPrompt', detail: 'Bash: rm' }, currentTool: { name: 'Bash', summary: 'rm' } }), now)).toBe('needsYou')
  })

  test('one that finished is done, whatever it did last', () => {
    expect(subAgentState(agent({ finished: true, lastActivityAt: minutesAgo(0) }), now)).toBe('done')
  })

  test('one running a tool works, however long the tool takes', () => {
    expect(subAgentState(agent({ currentTool: { name: 'Bash', summary: 'dotnet test' }, lastActivityAt: minutesAgo(30) }), now)).toBe('working')
  })

  test('one active in the last 10 minutes works; one silent for longer is idle', () => {
    expect(subAgentState(agent({ lastActivityAt: minutesAgo(9) }), now)).toBe('working')
    expect(subAgentState(agent({ lastActivityAt: minutesAgo(11) }), now)).toBe('idle')
    expect(subAgentState(agent({ lastActivityAt: null }), now)).toBe('idle')
  })

  test('a finished turn is not a question for you', () => {
    expect(subAgentState(agent({ attention: { kind: 'finished', detail: null } }), now)).toBe('working')
  })
})

describe('sub-agents grouped by workflow run', () => {
  test('each run is one group, named after its workflow, and Agent tool sub-agents share one', () => {
    const groups = groupSubAgents([
      agent({ id: 'f1', description: 'Fetch docs' }),
      agent({ id: 'w1', description: 'review:0', workflowRunId: 'wf_1', workflowName: 'skill-audit', workflowPhase: 'Review' }),
      agent({ id: 'w2', description: 'judge:0', workflowRunId: 'wf_1', workflowName: 'skill-audit', workflowPhase: 'Judge' }),
      agent({ id: 'w3', description: 'port:a', workflowRunId: 'wf_2', workflowName: null, workflowPhase: 'Port' }),
    ])

    expect(groups.map((g) => [g.title, g.agents.map((a) => a.id)])).toEqual([
      ['Sub-agents', ['f1']],
      ['Workflow skill-audit', ['w1', 'w2']],
      ['Workflow wf_2', ['w3']],
    ])
  })

  test('groups with work going on come first, newest activity first', () => {
    const groups = groupSubAgents([
      agent({ id: 'old', workflowRunId: 'wf_old', finished: true, lastActivityAt: minutesAgo(1) }),
      agent({ id: 'busy', workflowRunId: 'wf_busy', lastActivityAt: minutesAgo(5) }),
      agent({ id: 'tool', finished: true, lastActivityAt: minutesAgo(2) }),
    ], now)

    expect(groups.map((g) => g.agents[0].id)).toEqual(['busy', 'old', 'tool'])
  })
})

describe('the sub-agents panel', () => {
  test('says what each one is doing, with its phase, type, model and tokens', () => {
    render(<SubAgents now={now} agents={[
      agent({ id: 'w1', description: 'verify:follow', agentType: 'workflow-subagent', model: 'claude-opus-5-5', workflowRunId: 'wf_1',
        workflowName: 'switchboard-follow', workflowPhase: 'Verify', currentTool: { name: 'Bash', summary: 'dotnet test' },
        tokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 1_250_000 } }),
      agent({ id: 'f1', finished: true }),
      agent({ id: 'q1', description: 'Ask first', attention: { kind: 'questionToSimon', detail: 'Delete the branch?' } }),
    ]} />)

    expect(screen.getByRole('heading', { name: 'Sub-agents: 1 needs you, 1 working, 1 done' })).toBeTruthy()
    const run = screen.getByRole('region', { name: 'Workflow switchboard-follow' })
    const row = within(run).getByRole('listitem')
    expect(row.textContent).toContain('verify:follow')
    expect(row.textContent).toContain('Working')
    expect(row.textContent).toContain('Bash: dotnet test')
    expect(row.textContent).toContain('Verify')
    expect(row.textContent).toContain('workflow-subagent · claude-opus-5-5 · 1.3M tokens')
    expect(screen.getByText('Delete the branch?')).toBeTruthy()
    expect(screen.getAllByText('Done')).toHaveLength(1)
  })

  test('an idle one says when it was last active instead of claiming it works', () => {
    render(<SubAgents now={now} agents={[agent({ lastActivityAt: minutesAgo(90) })]} />)

    expect(screen.getByText('Idle')).toBeTruthy()
    expect(screen.getByText(/last active 1h ago/)).toBeTruthy()
  })

  test('one without a description is shown by its id', () => {
    render(<SubAgents now={now} agents={[agent({ id: 'abc123', description: '' })]} />)

    expect(screen.getByText('abc123')).toBeTruthy()
  })

  test('with none, it says so', () => {
    render(<SubAgents now={now} agents={[]} />)

    expect(screen.getByText('No sub-agents in this session yet.')).toBeTruthy()
  })
})
