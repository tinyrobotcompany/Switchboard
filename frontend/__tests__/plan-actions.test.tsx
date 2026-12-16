import { afterEach, describe, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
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
const entry = (plan: unknown): PlanEntry => ({ plan: plan as PlanState, workflow: null })
const planner = 'swb-plan-plant-care' // The fixtures' planner terminal.
const startingGame: StartingPlan = {
  id: 'game-two', idea: 'A game where LLM agents are part of the play.', agent: 'claudeCode', terminal: '0c9a2d1e-5b7f-4e3a-9c1d-2f4e6a8b0c1d',
  repository: { path: '/Users/simon/Projects/game-two', name: null, isNew: true }, startedAt: '2026-12-16T10:01:15Z',
}

/** A stand-in for the session overview: it reports the terminals it knows (null: not read yet) and what it was asked to open. */
function FakeOverview({ view, terminals }: { view: SessionsView; terminals: string[] | null }) {
  const key = terminals === null ? null : terminals.join('\n')
  useEffect(() => view.onSummary({ needsYou: 0, recentProjects: [], terminals: key === null ? null : key === '' ? [] : key.split('\n') }), [view, key])
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p data-hidden={String(view.hidden)}>Opening {view.opening?.terminal ?? 'nothing'}</p>
}

function serve(body: unknown) {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => (url === '/api/plans' ? answer(200, body) : answer(404, {}))))
}

async function showPlans(body: unknown, terminals: string[] | null = [planner, startingGame.terminal]) {
  serve(body)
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
    ['questions to answer', answers, 'Answer them in the planner\'s terminal.'],
    ['an approval', approval, 'Approve it in the planner\'s terminal.'],
  ])('a plan waiting for %s says where to act, and leads there (B3)', async (_, plan, where) => {
    const list = await showPlans({ plans: [entry(plan)], starting: [] })

    const waiting = within(list).getByRole('article')
    expect(within(waiting).getByText(where)).toBeDefined()
    expect(within(waiting).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
  })

  test('a plan that needs nothing from Simon says so (B3)', async () => {
    const list = await showPlans({ plans: [entry(building)], starting: [] })

    expect(within(within(list).getByRole('article')).getByText('Nothing needed from you now.')).toBeDefined()
  })

  test('Open its planner switches to Sessions and asks it to open that terminal (B4)', async () => {
    const list = await showPlans({ plans: [entry(answers)], starting: [] })

    fireEvent.click(within(list).getByRole('button', { name: 'Open its planner in Sessions' }))

    expect(screen.getByRole('tab', { name: /^Sessions/ }).getAttribute('aria-selected')).toBe('true')
    expect(screen.getByText(`Opening ${planner}`).dataset.hidden).toBe('false')
  })

  test('a planner whose terminal has ended is said to have ended, never offered as a dead link (B4)', async () => {
    const list = await showPlans({ plans: [entry(answers)], starting: [startingGame] }, [])

    for (const item of within(list).getAllByRole('article')) {
      expect(within(item).getByText('Its planner has ended.')).toBeDefined()
      expect(within(item).queryByRole('button', { name: 'Open its planner in Sessions' })).toBeNull()
    }
  })

  test('before Sessions has read its terminals, the way to the planner is offered', async () => {
    const list = await showPlans({ plans: [entry(answers)], starting: [] }, null)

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
