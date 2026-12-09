import { describe, expect, test } from 'vitest'
import { buildOverview, buildSidebar, cardFor, formatAge, formatTokens } from '../app/_overview/overview'
import type { SessionSnapshot } from '../app/_overview/types'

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
      agents: [{ id: 'a1', description: 'Review', attention: { kind: 'questionToSimon', detail: 'Merge now?' } }],
    }), now)

    expect(card).toMatchObject({ state: 'needsYou', stateLabel: 'Question for you', attentionDetail: 'Review: Merge now?' })
  })

  test('a sub-agent waiting makes the session need you, named by the sub-agent', () => {
    const card = cardFor(session({
      id: 's1',
      needsAttention: true,
      agents: [
        { id: 'a1', description: 'Write tests', attention: { kind: 'finished', detail: null } },
        { id: 'a2', description: 'Review', attention: { kind: 'permissionPrompt', detail: 'Bash: rm -rf build' } },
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

describe('buildSidebar', () => {
  const terminal = (id: string, sessionId: string | null, projectDirectory = '/p/Weather') =>
    ({ id, agent: 'claudeCode' as const, projectDirectory, startedAt: '2026-12-04T11:00:00Z', sessionId })

  test('each session appears once: needing Simon first, then those Switchboard runs, then by project', () => {
    const overview = buildOverview([
      session({ id: 'waiting', projectDirectory: '/p/Voxa', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'dotnet test' } }),
      session({ id: 'live', projectDirectory: '/p/Weather', currentTool: { name: 'Bash', summary: 'sh scripts/test.sh' } }),
      session({ id: 'other', projectDirectory: '/p/Weather', lastActivityAt: '2026-12-04T10:00:00Z' }),
      session({ id: 'skills', projectDirectory: '/p/skills', lastActivityAt: '2026-12-04T09:00:00Z' }),
    ], now)

    const sidebar = buildSidebar(overview, [terminal('t1', 'live')])

    expect(sidebar.needsYou.map((i) => [i.id, i.name, i.terminalId])).toEqual([['waiting', 'Voxa', null]])
    // Working now comes first, in its own section (Simon, 2026-12-09); Running here keeps the idle ones.
    expect(sidebar.working.map((i) => [i.id, i.name, i.terminalId, i.state])).toEqual([['live', 'Weather', 't1', 'working']])
    expect(sidebar.inSwitchboard).toEqual([])
    expect(sidebar.projects.map((p) => [p.project, p.items.map((i) => [i.id, i.name])])).toEqual([
      ['Weather', [['other', 'main']]],
      ['skills', [['skills', 'main']]],
    ])
  })

  test('a session Switchboard runs that needs Simon stays in Needs you, still opening its terminal', () => {
    const overview = buildOverview([
      session({ id: 'live', needsAttention: true, attention: { kind: 'questionToSimon', detail: null } }),
    ], now)

    const sidebar = buildSidebar(overview, [terminal('t1', 'live')])

    expect(sidebar.needsYou.map((i) => [i.id, i.terminalId])).toEqual([['live', 't1']])
    expect(sidebar.inSwitchboard).toEqual([])
  })

  test('a line shows the message as plain text, without markdown marks', () => {
    const overview = buildOverview([
      session({ id: 'done', attention: { kind: 'finished', detail: null }, lastMessage: { role: 'assistant', text: '## Done\n**Yes.** Run `dotnet test`, see [docs](https://x.example).' } }),
    ], now)

    expect(buildSidebar(overview, []).projects[0].items[0].label).toBe('Done Yes. Run dotnet test, see docs.')
  })

  test('a terminal whose session is not read yet is listed as starting', () => {
    const sidebar = buildSidebar(buildOverview([], now), [terminal('t1', null)])

    expect(sidebar.working).toEqual([
      { id: 't1', name: 'Weather', agent: 'Claude Code', label: 'Starting…', age: '', state: 'working', terminalId: 't1', open: true },
    ])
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

  test('the sidebar lists earlier sessions by project name, newest first', () => {
    const overview = buildOverview([
      session({ id: 'week', projectDirectory: '/p/Voxa', lastActivityAt: '2026-11-27T09:00:00Z' }),
      session({ id: 'two-days', projectDirectory: '/p/Tempo', lastActivityAt: '2026-12-02T09:00:00Z' }),
    ], now)

    expect(buildSidebar(overview, []).earlier.map((i) => [i.id, i.name])).toEqual([['two-days', 'Tempo'], ['week', 'Voxa']])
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

  test('a sidebar line is open when Switchboard runs it or it was active in the last 10 minutes', () => {
    const overview = buildOverview([
      session({ id: 'here', lastActivityAt: '2026-12-04T10:00:00Z' }),
      session({ id: 'recent', lastActivityAt: '2026-12-04T11:55:00Z' }),
      session({ id: 'closed', lastActivityAt: '2026-12-04T11:00:00Z' }),
    ], now)

    const sidebar = buildSidebar(overview, [{ id: 't1', agent: 'claudeCode', projectDirectory: '/p', startedAt: '2026-12-04T09:00:00Z', sessionId: 'here' }])
    const all = [...sidebar.inSwitchboard, ...sidebar.projects.flatMap((p) => p.items)]

    expect(Object.fromEntries(all.map((i) => [i.id, i.open]))).toEqual({ here: true, recent: true, closed: false })
  })
})

test('a session waiting for permission still shows the tool it waits on', () => {
  const card = cardFor(session({
    id: 's', needsAttention: true, attention: { kind: 'permissionPrompt', detail: 'gh pr create' }, currentTool: { name: 'Bash', summary: 'gh pr create' },
  }), now)

  expect(card).toMatchObject({ state: 'needsYou', activity: 'Bash: gh pr create' })
})

test('an agent in a long silent tool call outside Switchboard is open and working (Codex review of #118)', () => {
  const overview = buildOverview([
    session({ id: 'build', lastActivityAt: '2026-12-04T11:30:00Z', currentTool: { name: 'Bash', summary: 'dotnet test' } }),
  ], now)

  const item = buildSidebar(overview, []).working[0]

  expect(item).toMatchObject({ state: 'working', open: true })
})

test('every working agent is listed first, in Working, and nowhere else (Simon, 2026-12-09)', () => {
  const overview = buildOverview([
    session({ id: 'here', projectDirectory: '/p/Voxa', lastActivityAt: '2026-12-04T11:00:00Z' }),
    session({ id: 'busy-here', projectDirectory: '/p/Voxa', currentTool: { name: 'Bash', summary: 'dotnet test' } }),
    session({ id: 'busy-elsewhere', projectDirectory: '/p/skills', currentTool: { name: 'Read', summary: 'SKILL.md' } }),
    session({ id: 'idle', projectDirectory: '/p/skills', lastActivityAt: '2026-12-04T11:00:00Z' }),
  ], now)
  const terminal = (id: string, sessionId: string) => ({ id, agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T09:00:00Z', sessionId })

  const sidebar = buildSidebar(overview, [terminal('t1', 'here'), terminal('t2', 'busy-here')])

  expect(sidebar.working.map((i) => i.id).sort()).toEqual(['busy-elsewhere', 'busy-here'])
  const elsewhere = [...sidebar.inSwitchboard, ...sidebar.projects.flatMap((p) => p.items), ...sidebar.earlier].map((i) => i.id)
  expect(elsewhere).toEqual(['here', 'idle'])
})
