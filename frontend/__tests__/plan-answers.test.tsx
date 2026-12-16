import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanRefreshMs, PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import type { PlanEntry, PlanState } from '../app/_plan/api'
// Contract fixture: revision 7, waiting for answers in S3; Q-07 to Q-10 are open, Q-07 has three options.
import s3 from '../../test/fixtures/plan/good/plant-care-s3/plan.json'

// #173 + #171 (Simon, 2026-12-16): the planner's questions are answered in the Plan tab, one at a time, never in the
// terminal. Rules A1–A9 and K1–K4 in the PR, agreed with Simon before these tests.
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
const plan = () => structuredClone(s3) as unknown as PlanState
const entry = (state: PlanState): PlanEntry => ({ plan: state, workflow: null })

function Overview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return null
}

/** The server: the plans as `plans()` says on each read, and every other request recorded and answered by `reply`. */
function serve(plans: () => unknown, reply: (url: string, init: RequestInit) => ReturnType<typeof answer> = () => answer(201, { sent: 1, notice: 'sent' })) {
  const sent: { url: string; method: string; body: unknown }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (url === '/api/plans' && (init.method ?? 'GET') === 'GET') return answer(200, plans())
    sent.push({ url, method: init.method ?? 'GET', body: init.body ? JSON.parse(String(init.body)) : null })
    return reply(url, init)
  }))
  return sent
}

async function openForm() {
  render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  const list = await screen.findByRole('list', { name: 'Plans' })
  fireEvent.click(within(list).getByRole('button', { name: 'Answer questions' }))
  return screen.findByRole('form', { name: 'Answer the planner\'s questions' })
}

const field = (form: HTMLElement) => within(form).getByRole('textbox', { name: /^(Your answer|Why does it not apply\?)$/ }) as HTMLTextAreaElement

describe('answering the planner in the Plan tab, one question at a time (#173, #171)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  test('a plan waiting for answers says so and opens a form with its first open question (A1, A2)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })
    expect(within(list).getByText('Answer them here, one at a time.')).toBeDefined()
    expect(within(list).queryByText(/terminal/)).toBeNull()

    fireEvent.click(within(list).getByRole('button', { name: 'Answer questions' }))
    const form = await screen.findByRole('form', { name: 'Answer the planner\'s questions' })

    expect(within(form).getByText('Question 1 of 4')).toBeDefined()
    expect(within(form).getByText(plan().questions[6].text)).toBeDefined()
    for (const option of ['iPhone only', 'iPhone and iPad', 'iPhone, iPad and web']) expect(within(form).getByRole('button', { name: option })).toBeDefined()
  })

  test('picking an option fills the answer, which Simon can still edit (A2)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()

    fireEvent.click(within(form).getByRole('button', { name: 'iPhone and iPad' }))
    expect(field(form).value).toBe('iPhone and iPad')
    fireEvent.change(field(form), { target: { value: 'iPhone and iPad, later web' } })

    expect(field(form).value).toBe('iPhone and iPad, later web')
  })

  test('Next, Back, Later and Not applicable move through the questions and keep what was given (A3)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()

    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    expect(within(form).getByText('Question 2 of 4')).toBeDefined()
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    expect(within(form).getByText('Question 3 of 4')).toBeDefined()
    fireEvent.click(within(form).getByRole('button', { name: 'Not applicable' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    expect(within(form).getByText('Say why Q-09 does not apply.')).toBeDefined() // A reason is needed: it stays.
    fireEvent.change(field(form), { target: { value: 'No backend' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    expect(within(form).getByText('Question 4 of 4')).toBeDefined()

    expect(within(form).getByText('1 answered · 1 not applicable · 1 later · 1 open')).toBeDefined()
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    expect(field(form).value).toBe('Web')
  })

  test.each([
    ['too long', 'a'.repeat(4001), 'Keep the answer to Q-07 to 4,000 characters.'],
    ['with a control character', 'a\u0007b', 'Remove the control characters from the answer to Q-07.'],
  ])('an answer %s is refused before anything is sent, in Switchboard\'s words', async (_, text, error) => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()

    fireEvent.change(field(form), { target: { value: text } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))

    expect(within(form).getByText(error)).toBeDefined()
    expect(within(form).getByText('Question 1 of 4')).toBeDefined()
  })

  test('the answers are kept as a draft on this computer until they are sent (A4)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    let form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    cleanup()

    form = await openForm()

    expect(field(form).value).toBe('Web')
  })

  test('Send gives the planner every answer at once, for the revision Simon saw, then says it was sent (A5, A6)', async () => {
    const sent = serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(201, { sent: 3, notice: 'sent' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Not applicable' }))
    fireEvent.change(field(form), { target: { value: 'No backend' } })

    fireEvent.click(within(form).getByRole('button', { name: 'Send 3 answers to the planner' }))

    expect(await screen.findByText('Sent. The planner is reading your answers.')).toBeDefined()
    expect(sent).toEqual([{ url: '/api/plans/plant-care/replies', method: 'POST', body: { revision: 7, replies: [
      { kind: 'answer', target: 'Q-07', text: 'Web' },
      { kind: 'later', target: 'Q-08', text: null },
      { kind: 'notApplicable', target: 'Q-09', text: 'No backend' },
    ] } }])
    expect(localStorage.length).toBe(0)
  })

  test('a planner that has ended keeps the answers and says so', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(202, { sent: 1, notice: 'plannerEnded', message: 'Saved. Its planner has ended: start it again to read them.' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))

    expect(await screen.findByText('Saved. Its planner has ended: start it again to read them.')).toBeDefined()
  })

  test('a refused send says why and keeps every answer (A9)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(409, { error: 'the plan has moved on: reload it' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })

    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))

    expect(await within(form).findByText('the plan has moved on: reload it')).toBeDefined()
    expect(field(form).value).toBe('Web')
  })

  test('a question answered meanwhile in the terminal leaves the form, and its draft is never sent (A8)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = plan()
    const sent = serve(() => ({ plans: [entry(current)], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    fireEvent.change(field(form), { target: { value: 'Yes' } })

    current = plan()
    current.revision = 8
    current.questions[6].status = 'answered'
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs)) // The list's next read.

    await waitFor(() => expect(within(form).getByText('Question 1 of 3')).toBeDefined())
    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))
    expect(within(form).getByText('The planner changed the plan since you wrote these answers. Check them, then send again.')).toBeDefined() // R24: checked first.
    expect(sent).toEqual([])
    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))
    await screen.findByText('Sent. The planner is reading your answers.')
    expect(sent[0].body).toEqual({ revision: 8, replies: [{ kind: 'answer', target: 'Q-08', text: 'Yes' }] })
    vi.useRealTimers()
  })

  test.each([
    ['Yes, they are done', null, { kind: 'followUpsDone', target: 'S4', text: null }],
    ['Ask one more question', 'What about offline play?', { kind: 'moreFollowUps', target: 'S4', text: 'What about offline play?' }],
  ])('when the follow-up questions may end, Simon says so in the Plan tab: %s (A7)', async (choice, text, reply) => {
    const waiting = plan()
    waiting.waitingFor = { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] }
    const sent = serve(() => ({ plans: [entry(waiting)], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })
    fireEvent.click(within(list).getByRole('button', { name: 'Say if they are done' }))
    const form = await screen.findByRole('form', { name: 'Are the follow-up questions done?' })

    if (text !== null) {
      fireEvent.click(within(form).getByRole('button', { name: choice }))
      fireEvent.change(within(form).getByRole('textbox', { name: 'The question you want asked' }), { target: { value: text } })
      fireEvent.click(within(form).getByRole('button', { name: 'Send the question to the planner' }))
    } else {
      fireEvent.click(within(form).getByRole('button', { name: choice }))
    }

    await screen.findByText('Sent. The planner is reading your answers.')
    expect(sent[0].body).toEqual({ revision: 7, replies: [reply] })
  })
})

describe('a question of unexpected shape never breaks the Plan tab (R11, local review 2026-12-16)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  test('options that are not text are left out, and the question is still asked', async () => {
    const odd = plan()
    ;(odd.questions[6] as unknown as { options: unknown }).options = ['iPhone only', { label: 'x' }, 7]
    serve(() => ({ plans: [entry(odd)], starting: [] }))
    const form = await openForm()

    expect(within(form).getByText(odd.questions[6].text)).toBeDefined()
    expect(within(form).getByRole('button', { name: 'iPhone only' })).toBeDefined()
    expect(within(form).queryAllByRole('button', { pressed: false }).map((b) => b.textContent)).toEqual(['iPhone only'])
  })

  test.each([
    ['options given as one text', 'iOS'],
    ['a question text that is not text', null],
  ])('%s: the tab and its header stay', async (_, odd) => {
    const bad = plan()
    if (odd === null) (bad.questions[6] as unknown as { text: unknown }).text = { html: '<b>x</b>' }
    else (bad.questions[6] as unknown as { options: unknown }).options = odd
    serve(() => ({ plans: [entry(bad)], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    fireEvent.click(within(await screen.findByRole('list', { name: 'Plans' })).getByRole('button', { name: 'Answer questions' }))

    await waitFor(() => expect(screen.getByRole('tab', { name: /^Plan/ })).toBeDefined())
    expect(screen.getByRole('button', { name: 'New plan' })).toBeDefined()
  })
})

describe('answers saved but not read yet are never offered again (R13, second review 2026-12-16)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  test('the form leaves out what was sent, and the card says it waits for the planner', async () => {
    serve(() => ({ plans: [{ ...entry(plan()), sent: ['Q-07'] }], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })
    expect(within(list).getByText('1 answer sent, waiting for the planner')).toBeDefined()

    fireEvent.click(within(list).getByRole('button', { name: 'Answer questions' }))
    const form = await screen.findByRole('form', { name: 'Answer the planner\'s questions' })

    expect(within(form).getByText('Question 1 of 3')).toBeDefined()
    expect(within(form).queryByText(plan().questions[6].text)).toBeNull()
  })

  test.each([
    ['every question', { waitingFor: null }, ['Q-07', 'Q-08', 'Q-09', 'Q-10'], '4 answers sent, waiting for the planner', 'Answer questions'],
    ['the end of the follow-ups', { waitingFor: { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] } }, ['S4'], 'Sent, waiting for the planner', 'Say if they are done'],
  ])('with %s sent, nothing is offered again until the planner reads it', async (_, patch, sent, says, action) => {
    const state = { ...plan(), ...(patch.waitingFor === null ? {} : patch) } as PlanState
    serve(() => ({ plans: [{ ...entry(state), sent }], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })

    expect(within(list).getByText(says)).toBeDefined()
    expect(within(list).queryByRole('button', { name: action })).toBeNull()
  })
})

describe('after the third review (R16–R18, R20; Simon 2026-12-16)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    vi.useRealTimers()
    localStorage.clear()
  })

  test.each([
    ['the plan changes while the form is open', null],
    ['the answers were drafted for an older revision', 6],
  ])('when %s, Send says so and sends nothing; the next Send uses the new revision (R24)', async (_, draftedAt) => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    if (draftedAt !== null) localStorage.setItem('switchboard.plan-answers.plant-care', JSON.stringify({ revision: draftedAt, answers: { 'Q-07': { kind: 'answer', text: 'Web' } } }))
    let current = plan()
    const sent = serve(() => ({ plans: [entry(current)], starting: [] }))
    const form = await openForm()
    if (draftedAt === null) {
      fireEvent.change(field(form), { target: { value: 'Web' } })
      current = { ...plan(), revision: 8 }
      await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    }
    const revision = draftedAt === null ? 8 : 7

    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))
    expect(within(form).getByText('The planner changed the plan since you wrote these answers. Check them, then send again.')).toBeDefined()
    expect(sent).toEqual([])
    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))

    await screen.findByText('Sent. The planner is reading your answers.')
    expect(sent[0].body).toEqual({ revision, replies: [{ kind: 'answer', target: 'Q-07', text: 'Web' }] })
  })

  test('a plan whose answers are all sent still leads to its planner (R16)', async () => {
    serve(() => ({ plans: [{ ...entry(plan()), sent: ['Q-07', 'Q-08', 'Q-09', 'Q-10'] }], starting: [] }))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })

    expect(within(list).getByRole('button', { name: 'Open its planner in Sessions' })).toBeDefined()
  })

  test('a send whose notice is queued says the planner is told later, never that it is reading them (R17)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(201, { sent: 1, notice: 'waiting' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Send 1 answer to the planner' }))

    expect(await screen.findByText('Saved. The planner is told once it finishes what it is doing.')).toBeDefined()
    expect(screen.queryByText('Sent. The planner is reading your answers.')).toBeNull()
  })

  test('the form closes when its plan leaves the list, and never reopens on its own (R18)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let listed = true
    serve(() => ({ plans: listed ? [entry(plan())] : [], starting: [] }))
    await openForm()

    listed = false
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    await waitFor(() => expect(screen.queryByRole('form', { name: 'Answer the planner\'s questions' })).toBeNull())
    listed = true
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(await screen.findByRole('list', { name: 'Plans' })).toBeDefined()
    expect(screen.queryByRole('form', { name: 'Answer the planner\'s questions' })).toBeNull()
  })

  test.each([['Archive'], ['Delete']])('%s clears the plan\'s saved draft, so a later plan never inherits it (R20)', async (action) => {
    localStorage.setItem('switchboard.plan-answers.plant-care', JSON.stringify({ 'Q-07': { kind: 'answer', text: 'Web' } }))
    serve(() => ({ plans: [entry(plan())], starting: [], archived: [] }), () => answer(204, null))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    const list = await screen.findByRole('list', { name: 'Plans' })

    fireEvent.click(within(list).getByRole('button', { name: action }))
    fireEvent.click(within(within(list).getByRole('group', { name: `${action} this plan?` })).getByRole('button', { name: action }))

    await waitFor(() => expect(localStorage.getItem('switchboard.plan-answers.plant-care')).toBeNull())
  })
})

describe('keeping or deleting old plans (K1–K4)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  async function showList(body: unknown, reply?: Parameters<typeof serve>[1]) {
    const sent = serve(() => body, reply ?? (() => answer(204, null)))
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    return { sent, list: await screen.findByRole('list', { name: 'Plans' }) }
  }

  test('Archive moves a plan out of the list (K2)', async () => {
    const { sent, list } = await showList({ plans: [entry(plan())], starting: [], archived: [] })

    fireEvent.click(within(list).getByRole('button', { name: 'Archive' }))
    const ask = within(list).getByRole('group', { name: 'Archive this plan?' }) // R26: it ends the planner, so it asks.
    expect(within(ask).getByText('Its planner is ended. You can restore the plan later.')).toBeDefined()
    expect(sent).toEqual([])
    fireEvent.click(within(ask).getByRole('button', { name: 'Archive' }))

    await waitFor(() => expect(sent).toEqual([{ url: '/api/plans/plant-care/archive', method: 'POST', body: null }]))
  })

  test('Delete asks first, says what is removed and what is not, and deletes only when confirmed (K3, K4)', async () => {
    const { sent, list } = await showList({ plans: [entry(plan())], starting: [], archived: [] })

    fireEvent.click(within(list).getByRole('button', { name: 'Delete' }))
    const ask = within(list).getByRole('group', { name: 'Delete this plan?' })
    expect(within(ask).getByText('Its plan files are removed for good, and its planner is ended. The project folder is not touched.')).toBeDefined()
    fireEvent.click(within(ask).getByRole('button', { name: 'Cancel' }))
    expect(sent).toEqual([])

    fireEvent.click(within(list).getByRole('button', { name: 'Delete' }))
    fireEvent.click(within(within(list).getByRole('group', { name: 'Delete this plan?' })).getByRole('button', { name: 'Delete' }))

    await waitFor(() => expect(sent).toEqual([{ url: '/api/plans/plant-care', method: 'DELETE', body: null }]))
  })

  test('archived plans are listed folded below, and can be restored or deleted (K2, K3)', async () => {
    const { sent } = await showList({ plans: [entry(plan())], starting: [], archived: [{ id: 'old-game', idea: 'An old game idea' }] })

    fireEvent.click(screen.getByRole('button', { name: 'Archived (1)' }))
    const archived = screen.getByRole('list', { name: 'Archived plans' })
    expect(within(archived).getByText('An old game idea')).toBeDefined()
    fireEvent.click(within(archived).getByRole('button', { name: 'Restore' }))
    await waitFor(() => expect(sent).toEqual([{ url: '/api/plans/archived/old-game/restore', method: 'POST', body: null }]))

    fireEvent.click(within(archived).getByRole('button', { name: 'Delete' }))
    fireEvent.click(within(within(archived).getByRole('group', { name: 'Delete this plan?' })).getByRole('button', { name: 'Delete' }))
    await waitFor(() => expect(sent[1]).toEqual({ url: '/api/plans/archived/old-game', method: 'DELETE', body: null }))
  })

  test('a refused change says why next to the plan', async () => {
    const { list } = await showList({ plans: [entry(plan())], starting: [], archived: [] }, () => answer(404, { error: 'This plan is no longer there. Reload the page.' }))

    fireEvent.click(within(list).getByRole('button', { name: 'Archive' }))
    fireEvent.click(within(within(list).getByRole('group', { name: 'Archive this plan?' })).getByRole('button', { name: 'Archive' }))

    expect(await within(list).findByText('This plan is no longer there. Reload the page.')).toBeDefined()
  })
})
