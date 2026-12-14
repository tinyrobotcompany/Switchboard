import { describe, expect, test } from 'vitest'
import { buildOverview, buildSidebar, cardFor, formatAge, formatTokens } from '../app/_overview/overview'
import type { SessionSnapshot, SubAgentSnapshot } from '../app/_overview/types'

const now = new Date('2026-12-04T12:00:00Z')

function session(overrides: Partial<SessionSnapshot> & { id: string }): SessionSnapshot {
  return {
    kind: 'claudeCode',
    title: null,
    projectDirectory: '/Users/example/Projects/Switchboard',
    worktreePath: null,
    gitBranch: 'main',
    model: null,
    startedAt: null,
    lastActivityAt: '2026-12-04T11:59:50Z',
    totalTokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 0 },
    currentTool: null,
    lastMessage: null,
    attention: null,
    needsAttention: false,
    agents: [],
    ...overrides,
  }
}

function subAgent(overrides: Partial<SubAgentSnapshot> & Pick<SubAgentSnapshot, 'id'>): SubAgentSnapshot {
  return {
    description: null, agentType: null, model: null, workflowRunId: null, workflowPhase: null, workflowName: null,
    startedAt: null, lastActivityAt: null, tokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 0 },
    currentTool: null, lastMessage: null, attention: null, finished: false, ...overrides,
  }
}

describe('formatAge', () => {
  test.each([
    ['2026-12-04T11:59:58Z', '2s ago'],
    ['2026-12-04T11:54:00Z', '6m ago'],
    ['2026-12-04T10:30:00Z', '1h ago'],
    ['2026-12-02T12:00:00Z', '2d ago'],
    ['2026-12-04T12:00:05Z', 'just now'],
  ])('%s is %s', (at, expected) => {
    expect(formatAge(at, now)).toBe(expected)
  })

  test('no activity yet', () => {
    expect(formatAge(null, now)).toBe('no activity yet')
  })
})

describe('formatTokens', () => {
  test.each([
    [0, '0 tokens'],
    [950, '950 tokens'],
    [41_200, '41k tokens'],
    [1_250_000, '1.3M tokens'],
  ])('%d is %s', (total, expected) => {
    expect(formatTokens(total)).toBe(expected)
  })
})

describe('cardFor', () => {
  test('shows agent, branch, activity, last message, tokens and age', () => {
    const card = cardFor(session({
      id: 's1',
      kind: 'codex',
      gitBranch: 'fix/retry',
      currentTool: { name: 'Bash', summary: 'npm test' },
      lastMessage: { role: 'assistant', text: 'Tests are running.' },
      totalTokens: { input: 1, output: 1, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 182_000 },
    }), now)

    expect(card).toMatchObject({
      id: 's1',
      agent: 'Codex',
      branch: 'fix/retry',
      state: 'working',
      stateLabel: 'Working',
      activity: 'Bash: npm test',
      lastMessage: 'Tests are running.',
      tokens: '182k tokens',
      age: '10s ago',
    })
  })

  test('an idle session without branch or messages still has readable fields', () => {
    const card = cardFor(session({ id: 's1', gitBranch: null, lastActivityAt: '2026-12-04T11:50:00Z' }), now)

    expect(card).toMatchObject({ agent: 'Claude Code', branch: 'no branch', state: 'idle', stateLabel: 'Idle', activity: '—', lastMessage: '' })
  })

  test.each([
    ['permissionPrompt', 'Permission requested'],
    ['workflowLaunchPrompt', 'Workflow launch prompt waiting'],
    ['questionToSimon', 'Question for you'],
    ['largeWorkflowWarning', 'Large workflow warning'],
    ['error', 'Stopped with an error'],
  ] as const)('attention %s reads "%s" with its detail', (kind, label) => {
    const card = cardFor(session({ id: 's1', attention: { kind, detail: 'Bash: gh pr create' }, needsAttention: true }), now)

    expect(card).toMatchObject({ state: 'needsYou', stateLabel: label, attentionDetail: 'Bash: gh pr create' })
  })

  test('a finished turn is shown as finished in its project, not as needing Simon', () => {
    const finished = session({ id: 's1', attention: { kind: 'finished', detail: null }, needsAttention: false })

    expect(cardFor(finished, now)).toMatchObject({ state: 'finished', stateLabel: 'Finished', attentionDetail: null })
    expect(buildOverview([finished], now)).toMatchObject({ needsYou: [], groups: [{ sessions: [{ id: 's1' }] }] })
  })

  test('a sub-agent waiting is shown even when the session itself has finished its turn', () => {
    const card = cardFor(session({
      id: 's1',
      needsAttention: true,
      attention: { kind: 'finished', detail: null },
      agents: [subAgent({ id: 'a1', description: 'Review', attention: { kind: 'questionToSimon', detail: 'Merge now?' } })],
    }), now)

    expect(card).toMatchObject({ state: 'needsYou', stateLabel: 'Question for you', attentionDetail: 'Review: Merge now?' })
  })

  test('a sub-agent waiting makes the session need you, named by the sub-agent', () => {
    const card = cardFor(session({
      id: 's1',
      needsAttention: true,
      agents: [
        subAgent({ id: 'a1', description: 'Write tests', attention: { kind: 'finished', detail: null } }),
        subAgent({ id: 'a2', description: 'Review', attention: { kind: 'permissionPrompt', detail: 'Bash: rm -rf build' } }),
      ],
    }), now)

    expect(card).toMatchObject({ state: 'needsYou', stateLabel: 'Permission requested', attentionDetail: 'Review: Bash: rm -rf build' })
  })
})

describe('buildOverview', () => {
  test('sessions that need Simon come first, longest waiting first, and leave their project group', () => {
    const overview = buildOverview([
      session({ id: 'busy', currentTool: { name: 'Edit', summary: 'a.ts' } }),
      session({ id: 'waiting-short', needsAttention: true, attention: { kind: 'questionToSimon', detail: null }, lastActivityAt: '2026-12-04T11:59:55Z' }),
      session({ id: 'waiting-long', needsAttention: true, attention: { kind: 'permissionPrompt', detail: null }, lastActivityAt: '2026-12-04T11:58:00Z' }),
    ], now)

    expect(overview.needsYou.map((c) => c.id)).toEqual(['waiting-long', 'waiting-short'])
    expect(overview.groups.flatMap((g) => g.sessions.map((c) => c.id))).toEqual(['busy'])
  })

  test('the other sessions are grouped by project folder, most recently active project and session first', () => {
    const overview = buildOverview([
      session({ id: 'sw-old', projectDirectory: '/p/Switchboard', lastActivityAt: '2026-12-04T10:00:00Z' }),
      session({ id: 'tempo', projectDirectory: '/p/Tempo', lastActivityAt: '2026-12-04T11:00:00Z' }),
      session({ id: 'sw-new', projectDirectory: '/p/Switchboard', lastActivityAt: '2026-12-04T11:59:00Z' }),
      session({ id: 'nowhere', projectDirectory: null, lastActivityAt: null }),
    ], now)

    expect(overview.groups.map((g) => [g.project, g.path, g.sessions.map((c) => c.id)])).toEqual([
      ['Switchboard', '/p/Switchboard', ['sw-new', 'sw-old']],
      ['Tempo', '/p/Tempo', ['tempo']],
      ['Unknown project', '', ['nowhere']],
    ])
  })

  test('no sessions gives an empty overview', () => {
    expect(buildOverview([], now)).toEqual({ needsYou: [], groups: [], earlier: [] })
  })
})

describe('buildSidebar: only the agents Switchboard runs, by what they need from Simon (Simon, 2026-12-10)', () => {
  const terminal = (id: string, sessionId: string | null, projectDirectory = '/p/Weather') =>
    ({ id, agent: 'claudeCode' as const, projectDirectory, startedAt: '2026-12-04T11:00:00Z', sessionId })
  const finished = { kind: 'finished' as const, detail: null }
  const reply = { role: 'assistant' as const, text: 'All **green**.' }

  test('a session running elsewhere is not listed, whatever its state', () => {
    const overview = buildOverview([
      session({ id: 'outside', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'git push' } }),
      session({ id: 'busy', currentTool: { name: 'Bash', summary: 'ls' } }),
    ], now)

    const sidebar = buildSidebar(overview, [], {}, now)

    expect([...sidebar.needsYou, ...sidebar.yourTurn, ...sidebar.working, ...sidebar.idle]).toEqual([])
  })

  test('each agent is in one section: needs you, your turn, working or idle', () => {
    const overview = buildOverview([
      session({ id: 'asks', projectDirectory: '/p/Voxa', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'git push' } }),
      session({ id: 'replied', projectDirectory: '/p/Tempo', attention: finished, lastMessage: reply }),
      session({ id: 'busy', projectDirectory: '/p/Weather', currentTool: { name: 'Bash', summary: 'sh scripts/test.sh' } }),
      session({ id: 'idle', projectDirectory: '/p/skills', attention: finished, lastMessage: reply, lastActivityAt: '2026-12-04T10:00:00Z' }),
    ], now)

    const sidebar = buildSidebar(overview, [terminal('t1', 'asks'), terminal('t2', 'replied'), terminal('t3', 'busy'), terminal('t4', 'idle')], {}, now)

    expect(sidebar.needsYou.map((i) => [i.terminalId, i.name, i.label])).toEqual([['t1', 'Voxa', 'git push']])
    expect(sidebar.yourTurn.map((i) => [i.terminalId, i.name, i.label])).toEqual([['t2', 'Tempo', 'All green.']])
    expect(sidebar.working.map((i) => [i.terminalId, i.name, i.label])).toEqual([['t3', 'Weather', 'Bash: sh scripts/test.sh']])
    expect(sidebar.idle.map((i) => [i.terminalId, i.name])).toEqual([['t4', 'skills']])
  })

  // The states of an agent and where each goes (Simon, 2026-12-10): a session that just stopped waits for his next
  // message, read or not; Idle is only for agents with nothing for ten minutes.
  const at = (iso: string) => Date.parse(iso)
  test.each([
    ['a finished turn with a reply he has not seen', { attention: finished, lastMessage: reply }, {}, 'yourTurn', true],
    ['a finished turn with a reply he has already seen (it stays his turn)', { attention: finished, lastMessage: reply }, { s: at('2026-12-04T11:59:50Z') }, 'yourTurn', false],
    ['a reply newer than what he last saw', { attention: finished, lastMessage: reply }, { s: at('2026-12-04T11:50:00Z') }, 'yourTurn', true],
    ['a turn he interrupted, or that finished without a reply', { attention: { kind: 'finished' as const, detail: 'interrupted' }, lastMessage: null }, {}, 'yourTurn', false],
    ['a turn silent for over two minutes without an end logged', { lastActivityAt: '2026-12-04T11:55:00Z', lastMessage: { role: 'user' as const, text: 'Go' } }, {}, 'yourTurn', false],
    ['a silent turn whose last message is a reply he has not seen (Codex review of #131)', { lastActivityAt: '2026-12-04T11:55:00Z', lastMessage: reply }, {}, 'yourTurn', true],
    ['a silent turn whose reply he has seen', { lastActivityAt: '2026-12-04T11:55:00Z', lastMessage: reply }, { s: at('2026-12-04T11:55:00Z') }, 'yourTurn', false],
    ['a stopped session still within ten minutes (Simon, 2026-12-10)', { attention: finished, lastMessage: reply, lastActivityAt: '2026-12-04T11:50:00Z' }, {}, 'yourTurn', true],
    ['a stopped session with nothing for over ten minutes is idle', { attention: finished, lastMessage: reply, lastActivityAt: '2026-12-04T11:49:59Z' }, {}, 'idle', false],
    ['a session that never got a first message', { lastMessage: null }, {}, 'idle', false],
  ] as const)('%s: %s', (_, overrides, seen, section, unread) => {
    const sidebar = buildSidebar(buildOverview([session({ id: 's', ...overrides })], now), [terminal('t1', 's')], seen, now)

    expect(sidebar[section].map((i) => [i.terminalId, i.unread])).toEqual([['t1', unread]])
  })

  test('a terminal whose session is not read yet is starting, so working', () => {
    const sidebar = buildSidebar(buildOverview([], now), [terminal('t1', null)], {}, now)

    expect(sidebar.working).toEqual([{ id: 't1', name: 'Weather', agent: 'Claude Code', label: 'Starting…', age: '', state: 'working', unread: false, terminalId: 't1' }])
  })
})

// Simon, 2026-12-10: an agent whose screen showed "Waiting for 1 dynamic workflow to finish" was listed as Your turn.
describe("what the agent's screen shows comes first (ADR-0008)", () => {
  test('work shown on screen is working, even after the turn finished', () => {
    const card = cardFor(session({ id: 's', attention: { kind: 'finished', detail: null }, lastMessage: { role: 'assistant', text: 'The pilot is running.' }, screenActivity: 'Waiting for 1 dynamic workflow to finish' }), now)

    expect(card).toMatchObject({ state: 'working', activity: 'Waiting for 1 dynamic workflow to finish' })
  })

  test('a tool left over from a finished turn never hides the work shown on screen (Codex review of #134)', () => {
    const card = cardFor(session({ id: 's', attention: { kind: 'finished', detail: null }, currentTool: { name: 'Bash', summary: 'ls' }, screenActivity: 'Waiting for 1 dynamic workflow to finish' }), now)

    expect(card).toMatchObject({ state: 'working', activity: 'Waiting for 1 dynamic workflow to finish' })
  })

  test('a tool running in the current turn says more than the spinner on screen', () => {
    const card = cardFor(session({ id: 's', currentTool: { name: 'Bash', summary: 'sh scripts/test.sh' }, screenActivity: 'Pondering…' }), now)

    expect(card).toMatchObject({ state: 'working', activity: 'Bash: sh scripts/test.sh' })
  })

  test('an approval on screen still comes before work shown there', () => {
    const card = cardFor(session({ id: 's', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'Allow GitHub to create a pull request?' }, screenActivity: 'Working' }), now)

    expect(card.state).toBe('needsYou')
  })
})

describe('earlier sessions (issue #72)', () => {
  test('a session quiet for more than 24 hours is earlier, unless it needs Simon', () => {
    const overview = buildOverview([
      session({ id: 'today', lastActivityAt: '2026-12-04T09:00:00Z' }),
      session({ id: 'two-days', lastActivityAt: '2026-12-02T09:00:00Z' }),
      session({ id: 'old-but-waiting', lastActivityAt: '2026-12-01T09:00:00Z', needsAttention: true, attention: { kind: 'questionToSimon', detail: null } }),
    ], now)

    expect(overview.groups.flatMap((g) => g.sessions.map((c) => c.id))).toEqual(['today'])
    expect(overview.earlier.map((c) => c.id)).toEqual(['two-days'])
    expect(overview.needsYou.map((c) => c.id)).toEqual(['old-but-waiting'])
  })
})

describe('recent activity (issue #100)', () => {
  test.each([
    ['9 minutes ago', '2026-12-04T11:51:00Z', true],
    ['11 minutes ago', '2026-12-04T11:49:00Z', false],
    ['never', null, false],
  ])('a session last active %s is recently active: %s', (_, lastActivityAt, expected) => {
    expect(cardFor(session({ id: 's', lastActivityAt }), now).recentlyActive).toBe(expected)
  })
})

describe('working or idle (Simon, 2026-12-09)', () => {
  test('a session between tool calls, with its turn not finished, is still working', () => {
    const card = cardFor(session({ id: 's', lastActivityAt: '2026-12-04T11:59:30Z', lastMessage: { role: 'user', text: 'Fix the tests' } }), now)

    expect(card).toMatchObject({ state: 'working', stateLabel: 'Working', activity: 'Thinking…' })
  })

  test('a turn quiet for more than two minutes without finishing is idle, not working forever', () => {
    expect(cardFor(session({ id: 's', lastActivityAt: '2026-12-04T11:57:59Z', lastMessage: { role: 'user', text: 'Go' } }), now).state).toBe('idle')
  })

  test('a session just started, before any prompt, is idle: no turn is running yet (Codex review of #118)', () => {
    expect(cardFor(session({ id: 's', lastActivityAt: '2026-12-04T11:59:58Z', lastMessage: null }), now)).toMatchObject({ state: 'idle', activity: '—' })
  })

  test('a finished turn is never working, even if a tool call was left open (Codex review of #118)', () => {
    const card = cardFor(session({ id: 's', attention: { kind: 'finished', detail: null }, currentTool: { name: 'Bash', summary: 'ls' } }), now)

    expect(card).toMatchObject({ state: 'finished', activity: '—' })
  })

  test('a finished turn is not working, however recent', () => {
    const card = cardFor(session({ id: 's', attention: { kind: 'finished', detail: null } }), now)

    expect(card.state).toBe('finished')
  })
})

test('a session waiting for permission still shows the tool it waits on', () => {
  const card = cardFor(session({
    id: 's', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'gh pr create' }, currentTool: { name: 'Bash', summary: 'gh pr create' },
  }), now)

  expect(card).toMatchObject({ state: 'needsYou', activity: 'Bash: gh pr create' })
})


describe('background shells', () => {
  const shells = [{ id: 'b1', command: 'npm run dev' }, { id: 'b2', command: 'sleep 600' }]
  test('a finished agent with shells has its own Background section even after ten minutes', () => {
    const s = session({ id: 's1', attention: { kind: 'finished', detail: null }, lastMessage: { role: 'assistant', text: 'Ready for your decision' }, lastActivityAt: '2026-12-04T10:00:00Z', backgroundShells: shells })
    const card = cardFor(s, now)
    expect(card.state).toBe('background')
    expect(card.activity).toBe('2 background shells · ready for your next instruction')
    const sidebar = buildSidebar(buildOverview([s], now), [{ id: 't1', sessionId: 's1', agent: 'claudeCode', projectDirectory: '/demo', startedAt: now.toISOString() }], {}, now)
    expect(sidebar.background.map(item => item.id)).toEqual(['s1'])
    expect(sidebar.working).toEqual([])
    expect(sidebar.idle).toEqual([])
  })
  test('a question or foreground work takes priority over background shells', () => {
    expect(cardFor(session({ id: 's1', backgroundShells: shells, needsAttention: true, attention: { kind: 'questionToSimon', detail: 'Proceed?' } }), now).state).toBe('needsYou')
    expect(cardFor(session({ id: 's1', backgroundShells: shells, currentTool: { name: 'Bash', summary: 'git status' } }), now).state).toBe('working')
    expect(cardFor(session({ id: 's1', backgroundShells: shells, screenActivity: 'Thinking…' }), now).state).toBe('working')
  })
})
