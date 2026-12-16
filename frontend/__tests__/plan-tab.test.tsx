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
    expect(within(prd).getByText('Simon approves the PRD')).toBeDefined()
    expect(within(prd).getByText('new project')).toBeDefined() // #197: a new project need not be on GitHub.

    const plans = screen.getAllByRole('article')
    const questions = plans.find((article) => within(article).queryByText('4 questions open') !== null)!
    const marked = within(within(questions).getByRole('list', { name: 'Steps' })).getAllByRole('listitem')
      .find((item) => item.getAttribute('aria-current') === 'step')!
    expect(marked.textContent).toContain('S3 Base questions')
    expect(within(questions).getByText('4 questions open')).toBeDefined()

    // A plan waiting for Simon comes first, so it is seen without scrolling.
    expect(within(plans[plans.length - 1]).queryByText('Building')).not.toBeNull()
  })

  test('a plan whose planner is working, one waiting for "follow-ups done", and a finished one each say so', async () => {
    const plan = waitingForA2 as PlanState
    const withSteps = (statuses: Record<string, PlanState['steps'][number]['status']>) =>
      plan.steps.map((step) => ({ ...step, status: statuses[step.id] ?? step.status }))
    const working = entry({ ...plan, waitingFor: null, steps: withSteps({ S6: 'working' }) }, 'drafting')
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

  test('a plan not waiting at an approval shows the next approval it will wait for (WF-07)', async () => {
    serve([s3])
    show()
    await openPlanTab()

    expect(within(card(s3.plan.idea)).getByText('Next approval A1: Simon approves the stack')).toBeDefined()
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
