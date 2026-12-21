import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { TerminalRefreshMs } from '../app/_overview/SessionOverview'
import { useEffect } from 'react'
import Page from '../app/page'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import type { PlanEntry, PlanState, StartingPlan } from '../app/_plan/api'
// Contract fixture plans (docs/contracts/plan-state.md), valid against plan-state.schema.json.
import answers from '../../test/fixtures/plan/good/plant-care-s3/plan.json'
import approval from '../../test/fixtures/plan/good/plant-care-a2/plan.json'
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'

vi.mock('../app/_terminal/TerminalView', () => ({
  default: ({ id, visible }: { id: string; visible: boolean }) => <div data-testid={`terminal ${id}`} data-visible={String(visible)} />,
}))

// #197 (Simon's first review): Start gives feedback at once, every status has an action, and the way to a planner is
// one click from its plan. Rules in the PR, agreed with Simon before these tests.
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
// Switchboard recorded the planner each fixture names, as for a plan it started (CP1).
const entry = (plan: unknown): PlanEntry => ({ plan: plan as PlanState, workflow: null, plannerTerminal: (plan as PlanState).planner.terminal })
const planner = 'swb-plan-plant-care' // The fixtures' planner terminal.
const startingGame: StartingPlan = {
  id: 'game-two', idea: 'A game where LLM agents are part of the play.', agent: 'claudeCode', terminal: '0c9a2d1e-5b7f-4e3a-9c1d-2f4e6a8b0c1d',
  repository: { path: '/Users/simon/Projects/game-two', name: null, isNew: true }, startedAt: '2026-12-01T10:01:15Z',
}

/** A stand-in for the session overview: it reports the terminals it knows (null: not read yet) and what it was asked to open. */
function FakeOverview({ view, terminals }: { view: SessionsView; terminals: string[] | null }) {
  const key = terminals === null ? null : terminals.join('\n')
  useEffect(() => view.onSummary({ needsYou: 0, recentProjects: [], terminals: key === null ? null : key === '' ? [] : key.split('\n') }), [view, key])
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p data-hidden={String(view.hidden)}>Opening {view.opening?.terminal ?? 'nothing'}</p>
}

/** The plans, and the terminals running (the fresh check before a planner opens, B4f). */
function serve(body: unknown, terminals: string[] = [planner, startingGame.terminal]) {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url === '/api/plans') return answer(200, body)
    if (url === '/api/terminals') return answer(200, terminals.map((id) => ({ id, agent: 'claudeCode', projectDirectory: '/p', startedAt: '2026-12-01T10:00:00Z' })))
    return answer(404, {})
  }))
}

async function showPlans(body: unknown, terminals: string[] | null = [planner, startingGame.terminal]) {
  serve(body, terminals ?? [planner, startingGame.terminal])
  render(<PlanTabs sessions={(view) => <FakeOverview view={view} terminals={terminals} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  return screen.findByRole('list', { name: 'Plans' })
}

const card = (list: HTMLElement, text: string) => within(list).getByText(text).closest('article') as HTMLElement

describe('a plan card says what to do, and leads to its planner (#197)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('a plan just started shows at once as starting, before its planner has written anything (B2)', async () => {
    const list = await showPlans({ plans: [], starting: [startingGame] })

    const game = card(list, startingGame.idea)
    expect(within(game).getByText('Starting')).toBeDefined()
    expect(within(game).getByText('Its planner is reading your idea.')).toBeDefined()
    expect(within(game).getByText('new project')).toBeDefined()
    expect(within(game).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
  })

  test('a plan listed both as starting and with its state is shown once, from its state', async () => {
    const list = await showPlans({ plans: [entry(answers)], starting: [{ ...startingGame, id: (answers as unknown as PlanState).id }] })

    expect(within(list).getAllByRole('article')).toHaveLength(1)
    expect(within(list).queryByText('Starting')).toBeNull()
  })

  test.each([
    // #173 (Simon, 2026-12-16): questions are answered here, never in the terminal. Approvals too (Simon, 2026-12-17,
    // APU1): one this tab cannot give yet (A2, a document) says so, and still leads to its planner.
    ['questions to answer', answers, 'Your turn: answer 4 questions', 'Answer questions'],
    ['an approval not given here yet', approval, 'This approval cannot be given here yet.', 'Open its planner in Sessions'],
  ])('a plan waiting for %s says where to act, and leads there (B3)', async (_, plan, where, action) => {
    const list = await showPlans({ plans: [entry(plan)], starting: [] })

    const waiting = within(list).getByRole('article')
    expect(within(waiting).getByText(where)).toBeDefined()
    expect(within(waiting).getByRole('button', { name: action })).toBeDefined()
  })

  test('a plan that needs nothing from Simon says so (B3)', async () => {
    const list = await showPlans({ plans: [entry(building)], starting: [] })

    expect(within(within(list).getByRole('article')).getByText('Nothing needed from you now.')).toBeDefined()
  })

  test('Open its planner switches to Sessions and asks it to open that terminal (B4)', async () => {
    const list = await showPlans({ plans: [entry(approval)], starting: [] })

    fireEvent.click(within(list).getByRole('button', { name: 'Open its planner in Sessions' }))

    await waitFor(() => expect(screen.getByRole('tab', { name: /^Sessions/ }).getAttribute('aria-selected')).toBe('true'))
    expect(screen.getByText(`Opening ${planner}`).dataset.hidden).toBe('false')
  })

  test('a planner whose terminal has ended is said to have ended, never offered as a dead link (B4)', async () => {
    const list = await showPlans({ plans: [entry(approval)], starting: [startingGame] }, [])

    for (const item of within(list).getAllByRole('article')) {
      expect(within(item).getByText('Its planner has ended.')).toBeDefined()
      expect(within(item).queryByRole('button', { name: 'Open its planner in Sessions' })).toBeNull()
    }
  })

  test('before Sessions has read its terminals, the way to the planner is offered', async () => {
    const list = await showPlans({ plans: [entry(approval)], starting: [] }, null)

    expect(within(list).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
  })

  test.each([
    ['a starting plan of another shape', { plans: [], starting: [{ id: 'x' }] }],
    ['a starting list that is not a list', { plans: [], starting: 'game-two' }],
  ])('%s makes the list unreadable, never half shown', async (_, body) => {
    serve(body)
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} terminals={[]} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))

    expect(await screen.findByText('Could not read the plans.')).toBeDefined()
  })

  test('a Switchboard that lists no starting plans still lists its plans', async () => {
    const list = await showPlans({ plans: [entry(building)] })

    expect(within(list).getAllByRole('article')).toHaveLength(1)
  })
})

describe('Open its planner, on the real page (#197, B4)', () => {
  const gameTerminal = { id: startingGame.terminal, agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/game-two', startedAt: '2026-12-16T10:01:15+00:00' }

  /** The real page, with the terminal list answering as `terminals` says on each read (null: the read fails). */
  async function page(terminals: () => unknown[] | null, starting: StartingPlan[] = [startingGame]) {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    vi.stubGlobal('fetch', vi.fn(async (url: string) => {
      if (url === '/api/plans') return answer(200, { plans: [], starting })
      if (url === '/api/terminals') {
        const list = terminals()
        return list === null ? answer(503, {}) : answer(200, list)
      }
      return answer(200, [])
    }))
    window.history.pushState(null, '', '/')
    render(<Page />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    return screen.findByRole('list', { name: 'Plans' })
  }

  test('a terminal list that could not be read says nothing about which planners ended (B4d)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let reads = 0
    const list = await page(() => (reads++ === 0 ? [gameTerminal] : null))
    await within(list).findByRole('button', { name: 'Open its planner in Sessions' })

    await act(() => vi.advanceTimersByTimeAsync(TerminalRefreshMs))
    expect(reads).toBeGreaterThan(1)

    expect(within(list).queryByText('Its planner has ended.')).toBeNull()
    expect(within(list).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
    vi.useRealTimers()
  })

  test('a planner started after the terminals were last read is not said to have ended (B4e)', async () => {
    // The terminals were read just before the start; the plan's start file is newer than that read.
    const list = await page(() => [], [{ ...startingGame, startedAt: new Date(Date.now() + 1000).toISOString() }])
    await waitFor(() => expect(within(list).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined())
    expect(within(list).queryByText('Its planner has ended.')).toBeNull()
  })

  test('a planner clicked before its terminal is listed, while it is still starting, is not marked ended (B4g)', async () => {
    let live = false
    const list = await page(() => (live ? [gameTerminal] : []), [{ ...startingGame, startedAt: new Date().toISOString() }])
    fireEvent.click(await within(list).findByRole('button', { name: 'Open its planner in Sessions' }))

    expect(await within(list).findByText('Its planner is still starting. Try again in a moment.')).toBeDefined()
    expect(within(list).queryByText('Its planner has ended.')).toBeNull()
    live = true
    fireEvent.click(within(list).getByRole('button', { name: 'Open its planner in Sessions' }))
    await waitFor(() => expect(screen.getByTestId(`terminal ${startingGame.terminal}`).dataset.visible).toBe('true'))
  })

  test('a planner marked ended is offered again once it is listed (B4g)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let live = true
    const list = await page(() => (live ? [gameTerminal] : []))
    const open = await within(list).findByRole('button', { name: 'Open its planner in Sessions' })
    live = false
    fireEvent.click(open)
    await within(list).findByText('Its planner has ended.')

    live = true
    await act(() => vi.advanceTimersByTimeAsync(TerminalRefreshMs))

    expect(within(list).queryByText('Its planner has ended.')).toBeNull()
    expect(within(list).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
    vi.useRealTimers()
  })

  test('a planner that is gone is checked before opening: nothing opens, and its card says it ended (B4f)', async () => {
    let live = true
    const list = await page(() => (live ? [gameTerminal] : []))
    const open = await within(list).findByRole('button', { name: 'Open its planner in Sessions' })
    live = false

    fireEvent.click(open)

    expect(await within(list).findByText('Its planner has ended.')).toBeDefined()
    expect(screen.queryByTestId(`terminal ${startingGame.terminal}`)).toBeNull()
    expect(screen.getByRole('tab', { name: /^Plan/ }).getAttribute('aria-selected')).toBe('true')
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('the planner opens in Sessions, in its own terminal', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    vi.stubGlobal('fetch', vi.fn(async (url: string) => {
      if (url === '/api/plans') return answer(200, { plans: [], starting: [startingGame] })
      if (url === '/api/terminals') {
        return answer(200, [{ id: startingGame.terminal, agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/game-two', startedAt: '2026-12-16T10:01:15+00:00' }])
      }
      return answer(200, [])
    }))
    window.history.pushState(null, '', '/')
    render(<Page />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })

    fireEvent.click(await within(list).findByRole('button', { name: 'Open its planner in Sessions' }))

    await waitFor(() => expect(screen.getByTestId(`terminal ${startingGame.terminal}`).dataset.visible).toBe('true'))
    expect(screen.getByRole('tab', { name: /^Sessions/ }).getAttribute('aria-selected')).toBe('true')
  })
})

test('PTC5 switching to Sessions stops the elapsed timer and returning recomputes from the start', async () => {
  vi.useFakeTimers()
  const start = {...startingGame, startedAt:new Date(Date.now()-40000).toISOString()}
  try {
    serve({plans:[],starting:[start]})
    render(<PlanTabs sessions={view => <FakeOverview view={view} terminals={null} />} />)
    await act(()=>vi.advanceTimersByTimeAsync(0))
    fireEvent.click(screen.getByRole('tab',{name:/^Plan/}))
    await act(()=>vi.advanceTimersByTimeAsync(0))
    expect(screen.getByRole('list',{name:'Plans'}).textContent).toContain('40 s')
    const before = vi.getTimerCount()
    fireEvent.click(screen.getByRole('tab',{name:/^Sessions/}))
    await act(()=>vi.advanceTimersByTimeAsync(0))
    expect(vi.getTimerCount()).toBe(before-1)
    await act(()=>vi.advanceTimersByTimeAsync(3000))
    fireEvent.click(screen.getByRole('tab',{name:/^Plan/}))
    await act(()=>vi.advanceTimersByTimeAsync(0))
    expect(screen.getByRole('list',{name:'Plans'}).textContent).toContain('43 s')
  } finally { cleanup(); vi.useRealTimers(); vi.unstubAllGlobals() }
})
