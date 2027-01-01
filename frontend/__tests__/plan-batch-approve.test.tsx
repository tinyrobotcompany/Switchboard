import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanRefreshMs, PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import type { PlanEntry, PlanState, WorkflowSummary } from '../app/_plan/api'
// Contract fixture: revision 41, waiting for A6 at S11 under workflow standard 4, in tinyrobotcompany/Switchboard.
import waitingForA6 from '../../test/fixtures/plan/batch/coding-factory/plan.json'
import standard4 from '../../test/fixtures/plan/workflows/standard-4.json'

// Approving a batch at A6 in the Plan tab: rules BA1 to BA26 in docs/rules/BA-batch-approval.md, agreed with Simon on
// 2026-12-28. The format was agreed with plan mode on #244.
const summaryOf = (workflow: typeof standard4): WorkflowSummary => ({
  name: workflow.name,
  version: workflow.version,
  steps: workflow.steps.map(({ id, name }) => ({ id, name })),
  approvals: workflow.approvals.map(({ id, step, what }) => ({ id, step, what })),
})
const Repo = 'tinyrobotcompany/Switchboard'
const RepliesUrl = '/api/plans/coding-factory/replies'
const BatchUrl = '/api/plans/coding-factory/batch' // BA15: factory code, since it reads the board.
const BatchesUrl = '/api/plans/coding-factory/batches'
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
const a6 = () => structuredClone(waitingForA6) as unknown as PlanState
type Batch = { name: string; approvedAt: string; paused: { at: string; reason: string } | null; issues: { issue: number; title: string | null; state: string; reason: string | null }[] } | { name: string; unreadable: true }
type Summary = { name: string; issues: number; counts: Record<string, number>; paused: string | null } | null
const entry = (plan: PlanState, { workflow = summaryOf(standard4), batch = null }: { workflow?: WorkflowSummary | null; batch?: Summary } = {}): PlanEntry =>
  ({ plan, workflow, sent: [], batch } as PlanEntry)

type Item = { number: number; title: string; priority: string | null; status: string; reason: string; parent: null }
const item = (number: number, title: string, status = 'ready', priority: string | null = null): Item =>
  ({ number, title, priority, status, reason: status === 'ready' ? 'Ready for an agent' : 'An open pull request closes it', parent: null })
const BoardItems = [item(12, 'Ready one', 'ready', 'P1'), item(13, 'Taken', 'inProgress'), item(14, 'Also ready'), item(15, 'Ready too')]
const board = ({ items = BoardItems, truncated = false, canStart = true, inBatch = [] as number[] } = {}) => ({
  repository: Repo, readAt: '2026-12-28T09:00:00Z', truncated, items, runs: [], canStart, inBatch,
  counts: { ready: items.filter((i) => i.status === 'ready').length, inProgress: items.filter((i) => i.status === 'inProgress').length, needsDecision: 0, blocked: 0, notReady: 0 },
})

function Overview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return null
}

type Reply = ReturnType<typeof answer> | Promise<ReturnType<typeof answer>>
/** The server: the plans, the board, the batches and the replies, each as its function says on each request. */
function serve(plans: () => PlanEntry[], {
  read = () => answer(200, board()),
  reply = () => answer(201, { sent: 1, notice: 'sent' }),
  batches = () => answer(200, { batches: [] }),
}: { read?: () => Reply; reply?: () => Reply; batches?: () => Reply } = {}) {
  const posted: { url: string; body: { revision: number; issues?: number[]; replies?: { kind: string; target: string; text: string | null }[] } }[] = []
  const boardReads: unknown[] = []
  const batchReads: string[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const method = init.method ?? 'GET'
    if (url === '/api/plans' && method === 'GET') return answer(200, { plans: plans(), starting: [] })
    if (url === '/api/factory/board' && method === 'POST') {
      boardReads.push(JSON.parse(String(init.body)))
      return read()
    }
    if (url === BatchesUrl && method === 'GET') {
      batchReads.push(url)
      return batches()
    }
    if ((url === RepliesUrl || url === BatchUrl) && method === 'POST') {
      posted.push({ url, body: JSON.parse(String(init.body)) })
      return reply()
    }
    return answer(404, { error: 'not here' })
  }))
  return { posted, boardReads, batchReads }
}

async function showList() {
  render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  return screen.findByRole('list', { name: 'Plans' })
}

const cardOf = (list: HTMLElement) => within(list).getAllByRole('article').find((card) => within(card).queryByText(/Approval A6/) !== null)!
const button = (scope: HTMLElement, name: string | RegExp) => within(scope).getByRole('button', { name }) as HTMLButtonElement
const box = (scope: HTMLElement, issue: number) => within(scope).getByRole('checkbox', { name: `Build #${issue}` }) as HTMLInputElement
const order = (view: HTMLElement) => within(within(view).getByRole('list', { name: 'Build order' })).queryAllByRole('listitem').map((li) => li.textContent ?? '')
const orderNumbers = (view: HTMLElement) => order(view).map((text) => Number(/#(\d+)/.exec(text)?.[1]))
const unavailable = (control: HTMLElement) => control.getAttribute('aria-disabled') === 'true' || (control as HTMLButtonElement).disabled

/** Opens the picker from the plan's row and waits for its issues. */
async function openPicker() {
  const list = await showList()
  fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
  const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })
  await within(view).findByRole('checkbox', { name: 'Build #12' })
  return view
}

afterEach(() => {
  cleanup()
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('when the picker is offered (BA1 to BA3)', () => {
  test('a plan waiting for A6 under standard 4 offers the picker in its row (BA1)', async () => {
    serve(() => [entry(a6())])
    const card = cardOf(await showList())
    expect(card).toBeDefined() // Precondition: the plan is shown, waiting at A6.

    expect(within(card).getByText('Choose the issues to build.')).toBeDefined()
    expect(button(card, 'Choose issues for A6')).toBeDefined()
    expect(within(card).queryByText('This approval cannot be given here yet.')).toBeNull()
  })

  test.each([
    ['an older standard', { ...summaryOf(standard4), version: 3 }],
    ['another workflow', { ...summaryOf(standard4), name: 'custom', version: 9 }],
    ['a copy that cannot be read', null],
    ['a workflow without A6 at S11', { ...summaryOf(standard4), approvals: summaryOf(standard4).approvals.filter((a) => a.id !== 'A6') }],
  ])('under %s, A6 cannot be given here (BA2)', async (_, workflow) => {
    serve(() => [entry(a6(), { workflow })])
    const card = cardOf(await showList())
    expect(card).toBeDefined() // Precondition: shown, waiting at A6.

    expect(within(card).getByText('This approval cannot be given here yet.')).toBeDefined()
    expect(within(card).queryByRole('button', { name: 'Choose issues for A6' })).toBeNull()
  })

  test('a plan with no repository name says so and offers no picker (BA3)', async () => {
    const plan = a6()
    ;(plan as unknown as { repository: { name: string | null } }).repository.name = null
    serve(() => [entry(plan)])
    const card = cardOf(await showList())

    expect(within(card).getByText('This plan has no repository, so A6 cannot be given here.')).toBeDefined()
    expect(within(card).queryByRole('button', { name: 'Choose issues for A6' })).toBeNull()
  })
})

describe('the picker (BA4 to BA9)', () => {
  test('it opens in place of the list, focused on its heading, and reads the plan\'s repository board (BA4)', async () => {
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const { boardReads } = serve(() => [entry(a6())], { read: () => new Promise((resolve) => { release = resolve }) })
    const list = await showList()
    fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
    const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })

    expect(document.activeElement).toBe(within(view).getByRole('heading', { name: 'A6: choose the issues to build' }))
    expect(within(view).getByText(`Reading the issues of ${Repo}…`)).toBeDefined()
    expect(screen.queryByRole('list', { name: 'Plans' })).toBeNull()
    expect(boardReads).toEqual([{ repo: Repo }])

    await act(async () => release(answer(200, board())))
    expect(await within(view).findByRole('checkbox', { name: 'Build #12' })).toBeDefined()
  })

  test('a failed read shows the board\'s words with Try again and Back to plans, and nothing can be approved (BA4)', async () => {
    let fail = true
    const { boardReads } = serve(() => [entry(a6())], { read: () => (fail ? answer(409, { error: 'Log in to GitHub first: run gh auth login in a terminal, then try again.' }) : answer(200, board())) })
    const list = await showList()
    fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
    const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })

    expect(await within(view).findByText('Log in to GitHub first: run gh auth login in a terminal, then try again.')).toBeDefined()
    expect(button(view, 'Back to plans')).toBeDefined()
    expect(within(view).queryByRole('button', { name: 'Approve A6' }) === null || unavailable(button(view, 'Approve A6'))).toBe(true)

    fail = false
    fireEvent.click(button(view, 'Try again'))
    expect(await within(view).findByRole('checkbox', { name: 'Build #12' })).toBeDefined()
    expect(boardReads).toHaveLength(2)
  })

  test('only Ready issues can be chosen, as plain text, and the rest are counted (BA5)', async () => {
    const hostile = [...BoardItems, item(16, '<img src=x onerror=alert(1)>')]
    serve(() => [entry(a6())], { read: () => answer(200, board({ items: hostile })) })
    const view = await openPicker()

    expect(within(view).getAllByRole('checkbox').map((c) => c.getAttribute('aria-label') ?? (c as HTMLInputElement).labels?.[0]?.textContent)).toHaveLength(4)
    expect(within(view).queryByRole('checkbox', { name: 'Build #13' })).toBeNull()
    expect(within(view).getByText('1 other open issue is not Ready.')).toBeDefined()
    expect(within(view).getByText('P1')).toBeDefined()
    expect(within(view).getByText('<img src=x onerror=alert(1)>')).toBeDefined()
    expect(view.querySelector('img')).toBeNull()
  })

  test('an issue already waiting in a batch is shown but cannot be chosen (BA5)', async () => {
    serve(() => [entry(a6())], { read: () => answer(200, board({ inBatch: [14] })) })
    const view = await openPicker()

    const taken = box(view, 14)
    expect(taken.checked).toBe(false)
    expect(unavailable(taken)).toBe(true)
    expect(within(view).getByText('Already waiting in a batch.')).toBeDefined()
    fireEvent.click(taken)
    expect(order(view)).toEqual([])
  })

  test('a board with no Ready issue says so, and nothing can be approved (BA5)', async () => {
    serve(() => [entry(a6())], { read: () => answer(200, board({ items: [item(13, 'Taken', 'inProgress')] })) })
    const list = await showList()
    fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
    const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })

    expect(await within(view).findByText(`${Repo} has no Ready issue.`)).toBeDefined()
    expect(within(view).queryByRole('button', { name: 'Approve A6' }) === null || unavailable(button(view, 'Approve A6'))).toBe(true)
  })

  test.each([
    ['cut short', { truncated: true }, /first 200/],
    ['with no known folder', { canStart: false }, /cannot start an Agent in Chief/],
  ])('a board %s shows the board\'s note, and nothing can be approved (BA6)', async (_, shape, note) => {
    serve(() => [entry(a6())], { read: () => answer(200, board(shape)) })
    const view = await openPicker()
    fireEvent.click(box(view, 12))

    expect(within(view).getByText(note)).toBeDefined()
    expect(unavailable(button(view, 'Approve A6'))).toBe(true)
  })

  test('issues join the build order as they are checked, and leave it when unchecked (BA7)', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    fireEvent.click(box(view, 15))
    fireEvent.click(box(view, 12))
    fireEvent.click(box(view, 14))
    expect(orderNumbers(view)).toEqual([15, 12, 14])

    fireEvent.click(box(view, 12))
    expect(orderNumbers(view)).toEqual([15, 14])
    expect(order(view)[0]).toContain('Ready too')
  })

  test('Move up and Move down change the order, keep focus, and say where the issue is now (BA7)', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    for (const issue of [15, 12, 14]) fireEvent.click(box(view, issue))
    expect(unavailable(button(view, 'Move #15 up'))).toBe(true) // The ends cannot move further.
    expect(unavailable(button(view, 'Move #14 down'))).toBe(true)

    const up = button(view, 'Move #12 up')
    up.focus()
    fireEvent.click(up)
    expect(orderNumbers(view)).toEqual([12, 15, 14])
    expect(document.activeElement).toBe(button(view, 'Move #12 down')) // It reached the top, so focus moves to the other.
    expect(within(view).getByText('#12 is now 1st of 3.')).toBeDefined()

    const down = button(view, 'Move #15 down')
    down.focus()
    fireEvent.click(down)
    expect(orderNumbers(view)).toEqual([12, 14, 15])
    expect(document.activeElement).toBe(button(view, 'Move #15 up'))
    expect(within(view).getByText('#15 is now 3rd of 3.')).toBeDefined()
  })

  test('a moved issue in the middle keeps focus on the button pressed (BA7)', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    for (const issue of [15, 12, 14]) fireEvent.click(box(view, issue))
    const down = button(view, 'Move #15 down')
    down.focus()
    fireEvent.click(down)

    expect(orderNumbers(view)).toEqual([12, 15, 14])
    expect(document.activeElement).toBe(button(view, 'Move #15 down'))
    expect(within(view).getByText('#15 is now 2nd of 3.')).toBeDefined()
  })

  test('at most 20 issues: with 20 checked the others cannot be (BA8)', async () => {
    const many = Array.from({ length: 21 }, (_, i) => item(100 + i, `Issue ${100 + i}`))
    serve(() => [entry(a6())], { read: () => answer(200, board({ items: many })) })
    const list = await showList()
    fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
    const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })
    await within(view).findByRole('checkbox', { name: 'Build #100' })
    for (let i = 0; i < 20; i++) fireEvent.click(box(view, 100 + i))

    const last = box(view, 120)
    expect(unavailable(last)).toBe(true)
    expect(within(view).getByText('A batch holds at most 20 issues.')).toBeDefined()
    fireEvent.click(last)
    expect(order(view)).toHaveLength(20)
    fireEvent.click(box(view, 100))
    expect(unavailable(box(view, 120))).toBe(false)
  })

  test('the view says how a batch runs (BA9)', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    expect(within(view).getByText('Switchboard starts these in this order, at most 2 at a time. Each Agent in Chief asks you about its issue first.')).toBeDefined()
  })
})

describe('deciding (BA10 to BA14)', () => {
  test('Approve A6 needs one issue, asks first with the order, and sends one approveBatch in that order (BA10)', async () => {
    const { posted } = serve(() => [entry(a6())])
    const view = await openPicker()
    expect(unavailable(button(view, 'Approve A6'))).toBe(true)
    fireEvent.click(button(view, 'Approve A6'))
    expect(screen.queryByRole('dialog')).toBeNull()

    fireEvent.click(box(view, 15))
    fireEvent.click(box(view, 12))
    fireEvent.click(button(view, 'Approve A6'))
    const ask = screen.getByRole('dialog', { name: 'Approve 2 issues for building?' })
    expect(within(within(ask).getByRole('list')).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['#15 Ready too', '#12 Ready one'])
    expect(within(ask).getByText('Each starts as soon as fewer than 2 runs are going.')).toBeDefined()
    expect(posted).toEqual([])

    fireEvent.click(button(ask, 'Approve'))
    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0]).toEqual({ url: BatchUrl, body: { revision: 41, issues: [15, 12] } })
  })

  test('one issue is "1 issue" in the dialog (BA10)', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    fireEvent.click(box(view, 14))
    fireEvent.click(button(view, 'Approve A6'))
    expect(screen.getByRole('dialog', { name: 'Approve 1 issue for building?' })).toBeDefined()
  })

  test('Request changes sends a requestChanges reply and no issues (BA11)', async () => {
    const { posted } = serve(() => [entry(a6())])
    const view = await openPicker()
    fireEvent.click(box(view, 12))
    fireEvent.click(button(view, 'Request changes'))
    fireEvent.change(within(view).getByRole('textbox', { name: 'What should change?' }), { target: { value: 'Build #14 first' } })
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(screen.getByRole('dialog'), 'Send request'))

    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].url).toBe(RepliesUrl)
    expect(posted[0].body.replies).toEqual([{ kind: 'requestChanges', target: 'A6', text: 'Build #14 first' }])
  })

  test('while sending nothing can be pressed and the dialog stays; once saved the batch view shows (BA12)', async () => {
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const { batchReads } = serve(() => [entry(a6())], {
      reply: () => new Promise((resolve) => { release = resolve }),
      batches: () => answer(200, { batches: [{ name: 'coding-factory-A6-r41', approvedAt: '2026-12-28T09:00:00Z', paused: null, issues: [{ issue: 12, title: 'Ready one', state: 'starting', reason: null }] }] }),
    })
    const view = await openPicker()
    fireEvent.click(box(view, 12))
    fireEvent.click(button(view, 'Approve A6'))
    const ask = screen.getByRole('dialog', { name: 'Approve 1 issue for building?' })
    fireEvent.click(button(ask, 'Approve'))

    await waitFor(() => expect(unavailable(button(ask, 'Sending…'))).toBe(true)) // The confirming button says it is sending (APU9).
    expect(unavailable(button(ask, 'Cancel'))).toBe(true)
    expect(unavailable(box(view, 14))).toBe(true)
    fireEvent.keyDown(ask, { key: 'Escape', code: 'Escape' })
    expect(screen.getByRole('dialog')).toBeDefined()

    await act(async () => release(answer(201, { sent: 1, notice: 'sent' })))
    expect(await screen.findByText('A6 is approved. Switchboard is starting the first issues.')).toBeDefined()
    expect(await screen.findByText('Starting')).toBeDefined()
    expect(batchReads.length).toBeGreaterThan(0)
  })

  test('a refusal is shown in the server\'s words, the order is kept, and the board can be read again (BA13)', async () => {
    let items = BoardItems
    const { boardReads } = serve(() => [entry(a6())], {
      read: () => answer(200, board({ items })),
      reply: () => answer(409, { error: '#14 is no longer Ready. Read the board again.' }),
    })
    const view = await openPicker()
    for (const issue of [15, 14, 12]) fireEvent.click(box(view, issue))
    fireEvent.click(button(view, 'Approve A6'))
    fireEvent.click(button(screen.getByRole('dialog'), 'Approve'))

    expect(await within(view).findByText('#14 is no longer Ready. Read the board again.')).toBeDefined()
    expect(orderNumbers(view)).toEqual([15, 14, 12])

    items = BoardItems.map((i) => (i.number === 14 ? item(14, 'Also ready', 'inProgress') : i))
    fireEvent.click(button(view, 'Read the board again'))
    await waitFor(() => expect(boardReads).toHaveLength(2))
    await waitFor(() => expect(orderNumbers(view)).toEqual([15, 12]))
  })

  test.each([
    ['the planner moved on', (plan: PlanState) => { plan.waitingFor = null }, 'This plan no longer waits for A6.'],
    ['a new revision', (plan: PlanState) => { plan.revision = 42 }, null],
  ])('when %s with the dialog open, it closes and nothing is sent (BA14)', async (_, change, sentence) => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a6()
    const { posted, boardReads } = serve(() => [entry(current)])
    const view = await openPicker()
    fireEvent.click(box(view, 15))
    fireEvent.click(box(view, 12))
    fireEvent.click(button(view, 'Approve A6'))
    expect(screen.getByRole('dialog')).toBeDefined() // Precondition: the dialog is open.

    current = a6()
    change(current)
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(posted).toEqual([])
    if (sentence) {
      expect(within(view).getByText(sentence)).toBeDefined()
      expect(within(view).getByText('Not sent')).toBeDefined()
      expect(within(view).getByText(/#15.*#12/)).toBeDefined()
      expect(within(view).queryByRole('button', { name: 'Approve A6' })).toBeNull()
    } else {
      await waitFor(() => expect(boardReads.length).toBeGreaterThanOrEqual(2)) // The picker is shown as it is now.
      expect(orderNumbers(view)).toEqual([15, 12])
    }
  })
})

describe('the batch view (BA20 to BA24)', () => {
  const started: Batch = {
    name: 'coding-factory-A6-r41', approvedAt: '2026-12-28T09:00:00Z', paused: null, issues: [
      { issue: 14, title: 'Also ready', state: 'started', reason: null },
      { issue: 12, title: 'Ready one', state: 'starting', reason: null },
      { issue: 15, title: 'Ready too', state: 'waiting', reason: null },
      { issue: 16, title: null, state: 'skipped', reason: '#16 is not Ready.' },
      { issue: 17, title: 'Broken', state: 'failed', reason: 'The Agent in Chief could not be started: no tmux.' },
      { issue: 18, title: 'Out', state: 'removed', reason: 'Taken out by Simon.' },
    ],
  }
  const building = () => {
    const plan = a6()
    plan.waitingFor = null
    ;(plan as unknown as { steps: { id: string; status: string }[] }).steps.find((s) => s.id === 'S11')!.status = 'working'
    return plan
  }

  async function openBatches() {
    const list = await showList()
    const card = within(list).getAllByRole('article')[0]
    fireEvent.click(button(card, 'Show batches'))
    return screen.findByRole('region', { name: 'Batches' })
  }

  test.each([
    [{ name: 'coding-factory-A6-r41', issues: 3, counts: { started: 1, waiting: 2 }, paused: null }, 'Batch of 3: 1 started, 2 waiting'],
    [{ name: 'coding-factory-A6-r41', issues: 2, counts: { failed: 1, waiting: 1 }, paused: 'Its Agent in Chief ended within a minute.' }, 'Batch of 2: paused. Its Agent in Chief ended within a minute.'],
  ])('a plan with a batch sums up the newest on its card, with Show batches (BA21)', async (batch, text) => {
    serve(() => [entry(building(), { batch })])
    const list = await showList()
    const card = within(list).getAllByRole('article')[0]

    expect(within(card).getByText(text)).toBeDefined()
    expect(button(card, 'Show batches')).toBeDefined()
  })

  test('a plan without a batch has no Show batches (BA21)', async () => {
    serve(() => [entry(building())])
    const list = await showList()
    expect(within(list).queryByRole('button', { name: 'Show batches' })).toBeNull()
  })

  test('each issue is listed in Simon\'s order with its state in words (BA22)', async () => {
    serve(() => [entry(building(), { batch: { name: started.name, issues: 6, counts: {}, paused: null } })], { batches: () => answer(200, { batches: [started] }) })
    const view = await openBatches()
    const rows = await within(view).findAllByRole('listitem')

    expect(rows.map((row) => row.textContent)).toEqual([
      expect.stringMatching(/^1.*#14.*Also ready.*Started$/),
      expect.stringMatching(/^2.*#12.*Ready one.*Starting$/),
      expect.stringMatching(/^3.*#15.*Ready too.*Waiting$/),
      expect.stringMatching(/^4.*#16.*Skipped: #16 is not Ready\.$/),
      expect.stringMatching(/^5.*#17.*Broken.*Could not start: The Agent in Chief could not be started: no tmux\.$/),
      expect.stringMatching(/^6.*#18.*Out.*Taken out: Taken out by Simon\.$/),
    ])
  })

  test.each([
    [{ ...started, paused: { at: '2026-12-28T09:05:00Z', reason: 'Its Agent in Chief ended within a minute.' } }, 'Paused: Its Agent in Chief ended within a minute. Nothing more starts from this batch.'],
    [{ ...started, issues: started.issues.filter((i) => i.state !== 'waiting' && i.state !== 'starting') }, 'Finished.'],
    [{ name: 'coding-factory-A6-r40', unreadable: true } as Batch, 'This batch cannot be read, so no batch starts anything until it is fixed.'],
  ])('a paused, finished or unreadable batch says so (BA22)', async (batch, text) => {
    serve(() => [entry(building(), { batch: { name: batch.name, issues: 1, counts: {}, paused: null } })], { batches: () => answer(200, { batches: [batch] }) })
    const view = await openBatches()
    expect(await within(view).findByText(text)).toBeDefined()
  })

  test('the view reads again every 10 seconds and on Refresh, never two reads at once (BA23)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let release: ((value: ReturnType<typeof answer>) => void) | null = null
    let hold = false
    const { batchReads } = serve(() => [entry(building(), { batch: { name: started.name, issues: 6, counts: {}, paused: null } })], {
      batches: () => (hold ? new Promise((resolve) => { release = resolve }) : answer(200, { batches: [started] })),
    })
    const view = await openBatches()
    await within(view).findByText('Waiting')
    expect(batchReads).toHaveLength(1)

    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(batchReads).toHaveLength(2)

    hold = true
    fireEvent.click(button(view, 'Refresh'))
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(batchReads).toHaveLength(3) // A read under way is never overlapped.
    await act(async () => release!(answer(200, { batches: [started] })))
  })

  test('a failed read keeps what was shown and says so; a changed state is read out once (BA23)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let next: () => ReturnType<typeof answer> = () => answer(200, { batches: [started] })
    serve(() => [entry(building(), { batch: { name: started.name, issues: 6, counts: {}, paused: null } })], { batches: () => next() })
    const view = await openBatches()
    await within(view).findByText('Waiting')

    next = () => answer(500, { error: 'boom' })
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(within(view).getByText('Could not read the batches. Showing the last read.')).toBeDefined()
    expect(within(view).getByText('Waiting')).toBeDefined()

    const moved = { ...started, issues: started.issues.map((i) => (i.issue === 15 ? { ...i, state: 'starting' } : i)) }
    next = () => answer(200, { batches: [moved] })
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    const live = within(view).getByRole('status', { name: 'Batch changes' })
    expect(live.getAttribute('aria-live')).toBe('polite')
    expect(live.textContent).toBe('#15 is starting.')
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(live.textContent).toBe('#15 is starting.')
  })

  test('the view only reads: its only buttons are Refresh and Back to plans (BA24)', async () => {
    const { posted } = serve(() => [entry(building(), { batch: { name: started.name, issues: 6, counts: {}, paused: null } })], { batches: () => answer(200, { batches: [started] }) })
    const view = await openBatches()
    await within(view).findByText('Waiting')

    expect(within(view).getAllByRole('button').map((b) => b.textContent)).toEqual(['Refresh', 'Back to plans'])
    expect(posted).toEqual([])
  })
})

describe('keys and focus (BA26)', () => {
  test('the dialog starts on Approve, keeps Tab inside, cancels on Escape and gives focus back', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    fireEvent.click(box(view, 12))
    const opener = button(view, 'Approve A6')
    opener.focus()
    fireEvent.click(opener)
    const ask = screen.getByRole('dialog', { name: 'Approve 1 issue for building?' })

    expect(document.activeElement).toBe(button(ask, 'Approve'))
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab' })
    expect(ask.contains(document.activeElement)).toBe(true)
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab', shiftKey: true })
    expect(ask.contains(document.activeElement)).toBe(true)
    fireEvent.keyDown(document.activeElement!, { key: 'Escape', code: 'Escape' })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(button(view, 'Approve A6'))
  })

  test('every control of the picker is a native button or checkbox', async () => {
    serve(() => [entry(a6())])
    const view = await openPicker()
    fireEvent.click(box(view, 12))
    fireEvent.click(box(view, 14))

    for (const control of within(view).getAllByRole('button')) expect(control.tagName).toBe('BUTTON')
    for (const control of within(view).getAllByRole('checkbox')) expect((control as HTMLInputElement).type).toBe('checkbox')
  })
})

describe('regressions (BA4, BA12)', () => {
  test('an older board read that answers last never replaces a newer one (BA4)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a6()
    let releaseFirst: (value: ReturnType<typeof answer>) => void = () => {}
    let reads = 0
    serve(() => [entry(current)], {
      read: () => (++reads === 1
        ? new Promise((resolve) => { releaseFirst = resolve })
        : answer(200, board({ items: BoardItems.map((i) => (i.number === 14 ? item(14, 'Also ready', 'inProgress') : i)) }))),
    })
    const list = await showList()
    fireEvent.click(button(cardOf(list), 'Choose issues for A6'))
    const view = await screen.findByRole('region', { name: 'A6: choose the issues to build' })

    current = a6()
    current.revision = 42
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    await within(view).findByRole('checkbox', { name: 'Build #12' })
    expect(within(view).queryByRole('checkbox', { name: 'Build #14' })).toBeNull() // Precondition: the newer board is shown.

    await act(async () => releaseFirst(answer(200, board())))
    expect(within(view).queryByRole('checkbox', { name: 'Build #14' })).toBeNull()
  })

  test('a planner that was not told is said after the approval (BA12, CP7)', async () => {
    serve(() => [entry(a6())], { reply: () => answer(202, { sent: 1, notice: 'plannerEnded', message: 'Saved. Its planner has ended: start it again to read them.' }) })
    const view = await openPicker()
    fireEvent.click(box(view, 12))
    fireEvent.click(button(view, 'Approve A6'))
    fireEvent.click(button(screen.getByRole('dialog'), 'Approve'))

    expect(await screen.findByText('A6 is approved. Switchboard is starting the first issues.')).toBeDefined()
    expect(screen.getByText('Saved. Its planner has ended: start it again to read them.')).toBeDefined()
  })
})
