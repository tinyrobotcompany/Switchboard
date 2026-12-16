import { describe, expect, test } from 'vitest'
import { subAgentState } from '../app/_overview/subAgentState'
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
