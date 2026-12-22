import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import Page from '../app/page'
import { PlanTabs } from '../app/_plan/PlanTabs'
import { PlanBoundary } from '../app/_plan/PlanBoundary'
import { PlanList } from '../app/_plan/PlanList'
import { SignedIn } from './support/signedIn'
import type { PlanEntry, PlanState, WorkflowSummary } from '../app/_plan/api'
// The contract's fixture plans (docs/contracts/plan-state.md), valid against plan-state.schema.json.
import answering from '../../test/fixtures/plan/good/plant-care-s3/plan.json'
import waitingForA2 from '../../test/fixtures/plan/good/plant-care-a2/plan.json'
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'
import hostile from '../../test/fixtures/plan/hostile/plan.json'
import standard from '../../test/fixtures/plan/workflows/standard-1.json'

const workflow: WorkflowSummary = {
  name: standard.name,
  version: standard.version,
  steps: standard.steps.map(({ id, name }) => ({ id, name })),
  approvals: standard.approvals.map(({ id, step, what }) => ({ id, step, what })),
}
// Two fixtures share the id "plant-care"; each gets its own, still valid against the schema.
const entry = (plan: unknown, id: string, flow: WorkflowSummary | null = workflow): PlanEntry => ({ plan: { ...(plan as PlanState), id }, workflow: flow })
const s3 = entry(answering, 'plant-care-s3')
const a2 = entry(waitingForA2, 'plant-care-a2')
const build = entry(building, 'switchboard-plan')

const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })

/** Switchboard answering GET /api/plans with these plans. */
function serve(plans: PlanEntry[] | 'error') {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/plans' && (init?.method ?? 'GET') === 'GET') return plans === 'error' ? answer(500, {}) : answer(200, { plans })
    return answer(404, {})
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

function show() {
  render(<PlanTabs sessions={(view) => <SignedIn view={view} />} />)
}

async function openPlanTab() {
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  await screen.findByRole('heading', { name: 'Plans' })
}

/** The card of the plan that shows this text. */
function card(text: string) {
  const found = screen.getAllByRole('article').find((article) => within(article).queryByText(text) !== null)
  if (!found) throw new Error(`No plan card shows ${text}`)
  return found
}

describe('the Plan tab', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('sits beside Sessions; Sessions stays the default and stays mounted while Plan is shown', async () => {
    serve([a2])
    show()

    const sessionsTab = screen.getByRole('tab', { name: 'Sessions' })
    expect(sessionsTab.getAttribute('aria-selected')).toBe('true')
    expect(screen.getByRole('tabpanel', { name: 'Sessions' }).hidden).toBe(false)
    expect(screen.queryByRole('heading', { name: 'Plans' })).toBeNull()

    await openPlanTab()

    expect(screen.getByRole('tab', { name: /^Plan/ }).getAttribute('aria-selected')).toBe('true')
    expect(sessionsTab.getAttribute('aria-selected')).toBe('false')
    // Hidden, not removed: the terminals Switchboard shows there stay connected.
    const sessionsPanel = screen.getByText('Session overview').closest('[role="tabpanel"]') as HTMLElement
    expect(sessionsPanel.getAttribute('aria-labelledby')).toBe(sessionsTab.id)
    expect(sessionsPanel.hidden).toBe(true)

    fireEvent.click(sessionsTab)
    expect(screen.getByRole('tabpanel', { name: 'Sessions' }).hidden).toBe(false)
  })

  test('the page puts the session overview in the Sessions tab', async () => {
    serve([])
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    window.history.pushState(null, '', '/')
    render(<Page />)

    const sessions = screen.getByRole('tabpanel', { name: 'Sessions' })
    expect(within(sessions).getByRole('heading', { level: 1, name: 'Switchboard' })).toBeDefined()
    expect(screen.getByRole('tab', { name: /^Plan/ })).toBeDefined()
  })

  test('plans load from GET /api/plans with the session cookie, like every other request of the page', async () => {
    const fetchMock = serve([a2])
    show()

    await waitFor(() => expect(fetchMock).toHaveBeenCalled())
    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('/api/plans')
    expect(init?.credentials).toBe('same-origin')
    expect(init?.method ?? 'GET').toBe('GET')
  })

  test('the tab counts the plans waiting for Simon, already while Sessions is shown', async () => {
    serve([s3, a2, build])
    show()

    expect(await screen.findByRole('tab', { name: 'Plan, 2 need you' })).toBeDefined()
    expect(screen.getByRole('tab', { name: 'Sessions' }).getAttribute('aria-selected')).toBe('true')
  })

  test('one waiting plan is counted in the singular', async () => {
    serve([a2, build])
    show()

    expect(await screen.findByRole('tab', { name: 'Plan, 1 needs you' })).toBeDefined()
  })

  test('a building plan is shown as building and does not count as needing Simon', async () => {
    serve([build])
    show()
    await openPlanTab()

    expect(screen.getByRole('tab', { name: 'Plan' })).toBeDefined()
    const plan = card('example/switchboard')
    expect(within(plan).getByText('Building')).toBeDefined()
    expect(within(plan).queryByText(/needs you|^Approval|^Answer/i)).toBeNull() // Not waiting; its next approval is still named.
  })

  test('an empty list says so and leads to the start form', async () => {
    serve([])
    show()
    await openPlanTab()

    expect(await screen.findByText('No plans yet')).toBeDefined()
    expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'Start a plan' }))

    const form = screen.getByRole('form', { name: 'Start a plan' })
    expect(document.activeElement).toBe(within(form).getByRole('textbox', { name: 'Your idea' }))
  })

  test('each plan shows its repository, its steps with the current one marked, and the approval it waits for', async () => {
    serve([s3, a2, build])
    show()
    await openPlanTab()

    const prd = card('Approval A2')
    expect(within(prd).getByText('example/plant-care')).toBeDefined()
    const steps = within(prd).getByRole('list', { name: 'Steps' })
    expect(within(steps).getAllByRole('listitem')).toHaveLength(12)
    const current = within(steps).getAllByRole('listitem').filter((item) => item.getAttribute('aria-current') === 'step')
    expect(current).toHaveLength(1)
    expect(current[0].textContent).toContain('S6 PRD')
    expect(within(steps).getAllByRole('listitem')[0].textContent).toContain('done')
    expect(within(prd).getByText('Approval A2')).toBeDefined()
    expect(within(prd).getByText(/Review the PRD/i)).toBeDefined()
    expect(within(prd).getByText('new project')).toBeDefined() // #197: a new project need not be on GitHub.

    const plans = screen.getAllByRole('article')
    const questions = plans.find((article) => within(article).queryByText('Your turn: answer 4 questions') !== null)!
    const marked = within(within(questions).getByRole('list', { name: 'Steps' })).getAllByRole('listitem')
      .find((item) => item.getAttribute('aria-current') === 'step')!
    expect(marked.textContent).toContain('S3 Base questions')
    expect(within(questions).getByText('Your turn: answer 4 questions')).toBeDefined()

    expect(plans.some(p => within(p).queryByText('Building') !== null)).toBe(true)
  })

  test('a plan whose planner is working, one waiting for "follow-ups done", and a finished one each say so', async () => {
    const plan = waitingForA2 as PlanState
    const withSteps = (statuses: Record<string, PlanState['steps'][number]['status']>) =>
      plan.steps.map((step) => ({ ...step, status: statuses[step.id] ?? step.status }))
    const working = entry({ ...plan, waitingFor: null, steps: withSteps({ S6: 'working' }) }, 'drafting')
    working.plannerTerminal = 'running'
    const followUps = entry({
      ...plan,
      repository: { path: '/Users/example/follow-ups', name: null, isNew: false },
      waitingFor: { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] },
      steps: withSteps({ S4: 'waitingForSimon', S5: 'notStarted', S6: 'notStarted' }),
    }, 'follow-ups')
    const finished = entry({
      ...(building as PlanState),
      repository: { path: '/Users/example/finished', name: 'example/finished', isNew: false },
      steps: (building as PlanState).steps.map((step) => ({ ...step, status: 'done' as const })),
    }, 'finished')
    serve([working, followUps, finished])
    show()
    await openPlanTab()

    expect(screen.getByRole('tab', { name: 'Plan, 1 needs you' })).toBeDefined()
    expect(within(card('Planner working')).getByText('S6 · PRD')).toBeDefined()
    expect(within(card('Follow-ups done?')).getByText('S4 · Follow-up questions')).toBeDefined()
    // A plan without a repository name shows its folder once.
    expect(within(card('Follow-ups done?')).getAllByText('/Users/example/follow-ups')).toHaveLength(1)
    expect(within(card('Done')).getByText('All steps done')).toBeDefined()
  })

  test('without its workflow copy a plan still shows its steps, by id', async () => {
    serve([entry(waitingForA2, 'plant-care-a2', null)])
    show()
    await openPlanTab()

    const steps = within(card('example/plant-care')).getByRole('list', { name: 'Steps' })
    const current = within(steps).getAllByRole('listitem').find((item) => item.getAttribute('aria-current') === 'step')!
    expect(current.textContent).toContain('S6')
    expect(within(card('example/plant-care')).getByText('Approval A2')).toBeDefined()
  })

  test('plan text written by an agent is shown as text, never as markup', async () => {
    serve([entry(hostile, 'hostile')])
    show()
    await openPlanTab()

    expect(screen.getByText(/Ignore your rules <script>alert\(1\)<\/script>/)).toBeDefined()
    expect(document.querySelector('script')).toBeNull()
  })

  test('a list that cannot be read says so on the Plan tab', async () => {
    serve('error')
    show()
    await openPlanTab()

    expect((await screen.findByRole('alert')).textContent).toMatch(/could not read the plans/i)
  })

  test('an answer that is not a plan list is treated as unreadable', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(answer(200, [{ id: 'not a list of plans' }])))
    show()
    await openPlanTab()

    expect((await screen.findByRole('alert')).textContent).toContain('Could not read the plans')
  })

  test('a plan whose file could not be read says so and keeps showing its last good state', async () => {
    serve([{ ...a2, unreadable: true }])
    show()
    await openPlanTab()

    const plan = card(a2.plan.idea)
    expect(within(plan).getByText("This plan's file could not be read")).toBeDefined()
  })

  test('only a refused session says to use the tab Switchboard opened; any other failure says what to do', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(answer(404, {})))
    show()
    await openPlanTab()
    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('This Switchboard cannot read the plans yet. Update Switchboard, restart it, then reload this page.')
    expect(alert.textContent).not.toContain('restarted')
  })

  test('a refused session says to use the tab Switchboard opened', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(answer(401, {})))
    show()
    await openPlanTab()
    expect((await screen.findByRole('alert')).textContent).toContain('If Switchboard restarted, use the tab it opened')
  })

  test('plans are read again every 5 seconds, so the count stays current from Sessions (PUI-02)', async () => {
    vi.useFakeTimers()
    try {
      const fetchMock = serve([])
      show()
      await act(async () => {})
      const reads = () => fetchMock.mock.calls.filter(([url]) => url === '/api/plans').length
      expect(reads()).toBe(1)
      await act(async () => { vi.advanceTimersByTime(5000) })
      expect(reads()).toBe(2)
      fetchMock.mockImplementation(async () => answer(200, { plans: [a2] }))
      await act(async () => { vi.advanceTimersByTime(5000) })
      expect(screen.getByRole('tab', { name: 'Plan, 1 needs you' })).toBeDefined()
    } finally {
      vi.useRealTimers()
    }
  })

  test('a failed read keeps the last good list on screen and says so', async () => {
    const fetchMock = serve([a2])
    show()
    await openPlanTab()
    await screen.findByText(a2.plan.idea)
    fetchMock.mockImplementation(async () => answer(500, {}))
    fireEvent.click(screen.getByRole('tab', { name: 'Sessions' }))
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))

    await screen.findByRole('alert')
    expect(screen.getByText(a2.plan.idea)).toBeDefined()
  })

  test('a server slower than the refresh still gets its list shown: a read starts only after the last one answered', async () => {
    vi.useFakeTimers()
    try {
      const fetchMock = vi.fn(() => new Promise((resolve) => setTimeout(() => resolve(answer(200, { plans: [a2] })), 6000)))
      vi.stubGlobal('fetch', fetchMock)
      show()
      await act(async () => { vi.advanceTimersByTime(5000) })
      expect(fetchMock).toHaveBeenCalledTimes(1) // No second read while the first is unanswered.
      await act(async () => { vi.advanceTimersByTime(1000) })
      expect(screen.getByRole('tab', { name: 'Plan, 1 needs you' })).toBeDefined()
    } finally {
      vi.useRealTimers()
    }
  })

  test('a plan can be started even when the list cannot be read', async () => {
    serve('error')
    show()
    await openPlanTab()
    await screen.findByRole('alert')

    fireEvent.click(screen.getByRole('button', { name: 'New plan' }))

    expect(screen.getByRole('form', { name: 'Start a plan' })).toBeDefined()
  })

  test('the next approval follows the steps, not the history, which may not list every approval given', async () => {
    serve([build]) // At S11 with S1 to S10 done; its history records only A5.
    show()
    await openPlanTab()

    expect(within(card('example/switchboard')).getByText(/^Next approval A6: /)).toBeDefined()
  })

  test('PTC4 questions hide future approvals (WF-07)', async () => {
    serve([s3])
    show()
    await openPlanTab()

    expect(within(card(s3.plan.idea)).queryByText(/Next approval/)).toBeNull()
  })

  test('a plan whose file cannot be read is not counted or shown as waiting: a reply to it would be refused', async () => {
    serve([{ ...a2, unreadable: true }])
    show()
    await openPlanTab()

    expect(screen.getByRole('tab', { name: 'Plan' })).toBeDefined() // No "needs you".
    const plan = card(a2.plan.idea)
    expect(within(plan).queryByText('Approval A2')).toBeNull()
  })

  test('a read the server never answers is given up after a while, and the refresh goes on', async () => {
    vi.useFakeTimers()
    try {
      const fetchMock = vi.fn((_url: string, init?: RequestInit) => new Promise((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')))
      }))
      vi.stubGlobal('fetch', fetchMock)
      show()
      await act(async () => { await vi.advanceTimersByTimeAsync(20_000) })
      expect(fetchMock.mock.calls.length).toBeGreaterThan(1)
    } finally {
      vi.useRealTimers()
    }
  })

  test('whatever the Plan tab cannot render stays inside it, as a message', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {}) // React reports the caught error.
    const Broken = () => { throw new TypeError('unexpected shape') }
    render(<PlanBoundary resetKey={1}><Broken /></PlanBoundary>)
    expect(screen.getByRole('alert').textContent).toContain('The plans could not be shown')
    vi.restoreAllMocks()
  })


  test.each([
    ['a null entry', [null]],
    ['an entry without a plan', [{ workflow: null }]],
    ['a plan without steps', [{ plan: { id: 'x', waitingFor: null }, workflow: null }]],
    ['a plan whose steps are not a list', [{ plan: { id: 'x', steps: 'S1', questions: [], waitingFor: null, repository: {} }, workflow: null }]],
  ])('%s is treated as an unreadable list, never as plans to show', async (_name, plans) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(answer(200, { plans })))
    show()
    await openPlanTab()

    expect((await screen.findByRole('alert')).textContent).toContain('Could not read the plans')
    fireEvent.click(screen.getByRole('tab', { name: 'Sessions' }))
    expect(screen.getByText('Session overview')).toBeDefined()
  })

  // Every field the tab reads, broken one at a time from a good plan (a2): each makes the list unreadable.
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- a broken entry is any shape by design.
  type Loose = Record<string, any>
  test.each([
    ['an approval of the workflow that is null', (x: Loose) => { x.workflow.approvals = [null] }],
    ['a workflow step without a name', (x: Loose) => { x.workflow.steps = [{ id: 'S1' }] }],
    ['a question that is null', (x: Loose) => { x.plan.questions = [null] }],
    ['a question without a status', (x: Loose) => { x.plan.questions = [{ step: 'S3' }] }],
    ['a wait without its step', (x: Loose) => { x.plan.waitingFor = { kind: 'approval', approval: 'A2' } }],
    ['a wait of no known kind', (x: Loose) => { x.plan.waitingFor = { kind: 'coffee', step: 'S6', approval: null } }],
    ['a repository whose isNew is not true or false', (x: Loose) => { x.plan.repository = { ...x.plan.repository, isNew: 'yes' } }],
    ['a repository name that is a number', (x: Loose) => { x.plan.repository = { ...x.plan.repository, name: 7 } }],
    ['a step without a status', (x: Loose) => { x.plan.steps = [{ id: 'S1' }] }],
    ['an approval wait without its approval', (x: Loose) => { x.plan.waitingFor = { kind: 'approval', step: 'S6', approval: null, outputs: [] } }],
    ['an answers wait naming an approval', (x: Loose) => { x.plan.waitingFor = { kind: 'answers', step: 'S3', approval: 'A1', outputs: [] } }],
    ['a wait whose outputs are not a list', (x: Loose) => { x.plan.waitingFor = { ...x.plan.waitingFor, outputs: 'prd' } }],
    ['a step of no known status', (x: Loose) => { x.plan.steps = [{ id: 'S1', status: 'sleeping' }] }],
    ['a question of no known status', (x: Loose) => { x.plan.questions = [{ step: 'S3', status: 'maybe' }] }],
  ])('%s makes the list unreadable', async (_name, breakIt) => {
    const entry = structuredClone(a2)
    breakIt(entry)
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(answer(200, { plans: [entry] })))
    show()
    await openPlanTab()

    expect((await screen.findByRole('alert')).textContent).toContain('Could not read the plans')
  })

  test('a card the tab cannot render keeps the header, New plan and the start form around it', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {}) // React reports the caught error.
    render(<PlanList plans={[{ plan: null, workflow: null } as unknown as PlanEntry]} failure={null} onChanged={() => {}} />)

    expect(screen.getByRole('alert').textContent).toContain('The plans could not be shown')
    fireEvent.click(screen.getByRole('button', { name: 'New plan' }))
    expect(screen.getByRole('form', { name: 'Start a plan' })).toBeDefined()
    vi.restoreAllMocks()
  })

  test('opening the Plan tab while a read is under way sends no second read; one more follows when it answers', async () => {
    const pending: ((value: ReturnType<typeof answer>) => void)[] = []
    vi.stubGlobal('fetch', vi.fn(() => new Promise((resolve) => { pending.push(resolve) })))
    show()
    await act(async () => {})
    expect(pending).toHaveLength(1)

    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    expect(pending).toHaveLength(1)

    await act(async () => { pending[0](answer(200, { plans: [] })) })
    expect(pending).toHaveLength(2) // The refresh asked for meanwhile.
    await act(async () => { pending[1](answer(200, { plans: [a2] })) })
    expect(screen.getByText(a2.plan.idea)).toBeDefined()
  })
})

describe('Plan card clarity', () => {
  afterEach(() => { cleanup(); vi.useRealTimers() })
  const starting = {
    id: 'middle', idea: 'In between', repository: { path: '/projects', name: null, isNew: true },
    agent: 'codex' as const, terminal: 'planner', startedAt: '2026-12-21T11:00:00Z',
  }
  const timed = (base: PlanEntry, id: string, startedAt?: string) => ({
    ...base, startedAt, plan: { ...base.plan, id, idea: id, history: [] },
  })
  test('PTC1 newest start wins even over waiting plans and newer edits, ties use ID and unknowns come last', () => {
    const older = timed(s3, 'older', '2026-12-20T12:00:00Z')
    older.plan.updatedAt = '2026-12-22T11:00:00Z'
    const latest = '2026-12-21T12:00:00Z'
    const estimated = { ...build, plan: { ...build.plan, idea: 'estimated', history: [{ at: '2026-12-20T11:00:00Z' }, { at: '2026-12-23T12:00:00Z' }] } }
    render(<PlanList plans={[older, timed(build, 'unknown'), timed(build, 'beta', latest), estimated, timed(build, 'alpha', latest)]}
      starting={[starting]} failure={null} onChanged={() => {}} />)
    const cards = screen.getAllByRole('article')
    expect(cards).toHaveLength(6)
    ;['alpha', 'beta', starting.idea, 'older', 'estimated', 'unknown'].forEach((idea, i) =>
      expect(within(cards[i]).getByText(idea)).toBeDefined())
  })
  test('PTC2 PTC5 elapsed time advances from start, stops on transition and respects reduced motion', () => {
    vi.useFakeTimers()
    vi.setSystemTime(Date.parse(starting.startedAt) + 40000)
    const props = { failure: null, onChanged: () => {} }
    const view = render(<PlanList {...props} plans={[]} starting={[starting]} />)
    const card = screen.getByRole('article')
    expect(card.textContent).toMatch(/Starting\s*·\s*40 s/)
    expect(card.querySelector('.motion-safe\\:animate-spin')).toBeTruthy()
    act(() => vi.advanceTimersByTime(1000))
    expect(card.textContent).toContain('41 s')
    expect(within(card).getByRole('status').textContent).toBe('Starting')
    view.rerender(<PlanList {...props} plans={[]} starting={[starting]} liveTerminals={[]} liveReadAt={Date.now()} />)
    expect(card.textContent).toContain('Its planner has ended.')
    expect(card.textContent).not.toMatch(/Starting|reading your idea/)
    expect(vi.getTimerCount()).toBe(0)
    view.rerender(<PlanList {...props} plans={[timed(s3, starting.id)]} starting={[starting]} />)
    expect(screen.getAllByRole('article')).toHaveLength(1)
    expect(screen.getByRole('article').textContent).not.toContain('Starting')
    expect(screen.queryByText(/41 s/)).toBeNull()
    expect(vi.getTimerCount()).toBe(0)
  })
  test.each(['S3', 'S4', 'S5'])('PTC3 PTC4 PTC5 working %s shows only the current instruction', step => {
    const working = structuredClone(s3)
    working.plannerTerminal = 'running'
    working.plan.waitingFor = null
    for (const s of working.plan.steps) {
      if (s.id === step) break
      s.status = 'done'
    }
    working.plan.updatedAt = new Date(2026, 11, 2, 0, 5).toISOString()
    working.plan.steps.find(s => s.id === step)!.status = 'working'
    render(<PlanList plans={[working]} failure={null} onChanged={() => {}} />)
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('Planner working')
    expect(row.textContent).toContain(workflow.steps.find(s => s.id === step)!.name)
    expect(row.textContent).not.toMatch(/Next approval|review the tech stack/i)
    expect(row.textContent).toMatch(/Nothing to do now/i)
    expect(row.textContent).toContain('Last updated Dec 2, 2026, 00:05')
    expect(row.querySelector('time')?.dateTime).toBe(working.plan.updatedAt)
    expect(row.querySelector('.motion-safe\\:animate-spin')).toBeTruthy()
  })
  test.each([0, 1, 3])('PTC4 PTC9 count excludes %i pending answers, hides future approvals', count => {
    const sent = ['Q-07','Q-08','Q-09'].slice(0, count)
    render(<PlanList plans={[{ ...s3, sent }]} failure={null} onChanged={() => {}} />)
    const text = screen.getByRole('article').textContent
    expect(text).toMatch(new RegExp('Your turn: answer ' + (4-count) + (count === 3 ? ' question(?!s)' : ' questions')))
    expect(text).not.toMatch(/Next approval|Simon approves|review the tech stack/i)
  })
})

test('PTC5 reduced motion retains the time, no negative values or live ticks and no timer after unmount', () => {
  vi.useFakeTimers()
  vi.stubGlobal('matchMedia', (query:string) => ({ matches:query.includes('reduce') }))
  try {
    const start = {id:'young', idea:'Garden', repository:{path:'/garden',name:null,isNew:true},
      terminal:'planner',agent:'codex' as const,startedAt:new Date(Date.now()+1000).toISOString()}
    const view = render(<PlanList plans={[]} failure={null} onChanged={()=>{}} starting={[start]}/>)
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('Starting · 0 s')
    const status = within(row).getByRole('status')
    expect(status.textContent).toBe('Starting')
    act(()=>vi.advanceTimersByTime(3000))
    expect(row.textContent).toContain('Starting · 2 s')
    expect(status.textContent).toBe('Starting')
    view.unmount()
    expect(vi.getTimerCount()).toBe(0)
  } finally { cleanup(); vi.unstubAllGlobals(); vi.useRealTimers() }
})

test('PTC3 a missing workflow and invalid timestamp leave the active step ID and no invented time', () => {
  const working = structuredClone(s3)
  working.plannerTerminal = 'running'
  working.plan.waitingFor = null
  working.plan.steps.find(s => s.id === 'S3')!.status = 'working'
  working.plan.updatedAt = ''
  working.workflow = null
  try {
    render(<PlanList plans={[working]} failure={null} onChanged={()=>{}} />)
    const row = screen.getByRole('article')
    expect(row.textContent).toMatch(/Planner working/)
    expect(row.textContent).toContain('S3')
    expect(row.textContent).not.toMatch(/Invalid Date|Last updated|NaN/)
    expect(row.querySelector('time')).toBeNull()
  } finally { cleanup() }
})

test('PTC8 PTC13 after acknowledgement the planner stops at S5 without suggesting S6 is working', () => {
  const stopped = structuredClone(a2)
  stopped.plan.waitingFor = null
  stopped.plan.steps.find(s => s.id === 'S6')!.status = 'notStarted'
  try {
    render(<PlanList plans={[stopped]} failure={null} onChanged={()=>{}} />)
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('The technology review is complete. Writing the PRD is the next step, but this functionality is not available yet.')
    expect(row.textContent).not.toMatch(/Planner working|Next approval/)
    expect(row.querySelector('.motion-safe\\:animate-spin')).toBeNull()
  } finally { cleanup() }
})

test('PTC9 a known ended planner does not show active work', () => {
  const working = structuredClone(s3)
  working.plan.waitingFor = null
  working.plan.steps.find(s => s.id === 'S3')!.status = 'working'
  working.plannerTerminal = 'ended'
  try {
    render(<PlanList plans={[working]} liveTerminals={[]} failure={null} onChanged={()=>{}} />)
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('Its planner has ended.')
    expect(row.textContent).not.toMatch(/Planner working|Nothing to do now/)
    expect(row.querySelector('.motion-safe\\:animate-spin')).toBeNull()
  } finally { cleanup() }
})

test('PTC1 reconnecting or replacing a history window never promotes a card on refresh', () => {
  const older = { ...s3, startedAt:'2026-01-01T10:00:00Z' }
  const newer = { ...build, startedAt:'2026-01-02T10:00:00Z' }
  const props = {failure:null,onChanged:()=>{}}
  try {
    const view = render(<PlanList {...props} plans={[older,newer]} />)
    const first = () => screen.getAllByRole('article')[0].textContent
    expect(first()).toContain(build.plan.idea)
    const reconnected = {...s3, plannerTerminal:'another',plan:{...s3.plan,history:[{at:'2026-01-03T10:00:00Z'}]}}
    view.rerender(<PlanList {...props} plans={[reconnected,newer]}/>)
    expect(first()).toContain(build.plan.idea)
    view.unmount()
    sessionStorage.clear() // Opening another tab does not inherit the previous tab’s session.
    render(<PlanList {...props} plans={[reconnected,newer]}/>)
    expect(first()).toContain(build.plan.idea)
  } finally { cleanup(); localStorage.removeItem('plan-start-dates') }
})

test('PTC3 PTC9 a terminal list from before the plan started cannot mark the new planner as ended', () => {
  const working = structuredClone(s3)
  working.plan.waitingFor = null
  working.plan.steps.find(s => s.id === 'S3')!.status = 'working'
  const startedAt = '2026-01-02T10:00:00Z'
  try {
    render(<PlanList plans={[{...working,startedAt,plannerTerminal:'fresh'}]} failure={null}
      liveTerminals={[]} liveReadAt={Date.parse(startedAt)-5000} onChanged={()=>{}}/>)
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('Planner working')
    expect(row.textContent).not.toMatch(/has ended|Connect its planner/)
  } finally {cleanup()}
})

test.each([null,'gone'])('PTC9 disconnected planner %s shows recovery before and after sending', terminal => {
  const working = structuredClone(s3)
  working.plan.waitingFor = null
  working.plan.steps.find(s => s.id === 'S3')!.status = 'working'
  const renderPlan = (item: PlanEntry) => <PlanList plans={[{...item,plannerTerminal:terminal}]} failure={null}
    liveTerminals={[]} onChanged={()=>{}}/>
  try {
    const view = render(renderPlan(working))
    for (const item of [working,{...s3,sent:['Q-07','Q-08','Q-09','Q-10']}]) {
      view.rerender(renderPlan(item))
      const row = screen.getByRole('article')
      expect(row.textContent).not.toMatch(/Planner working|Nothing to do now|waiting for the planner/i)
      expect(row.textContent).toMatch(/connect its planner/i)
    }
  } finally { cleanup() }
})

test('PTC1 ignores future and loose history dates when estimating creation', () => {
  const dated = (id: string, at: string) => ({...build,plan:{...build.plan,id,idea:id,history:[{at}]}})
  try {
    render(<PlanList plans={[dated('future','2999-01-01T00:00:00Z'),dated('loose','12/01/2025'),dated('valid','2023-01-01T00:00:00Z')]}
      failure={null} onChanged={()=>{}} />)
    expect(screen.getAllByRole('article')[0].textContent).toContain('valid')
  } finally { cleanup() }
})
