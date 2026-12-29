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
// Switchboard recorded the planner its fixture names, as for a plan it started (CP1).
const entry = (state: PlanState): PlanEntry => ({ plan: state, workflow: null, plannerTerminal: state.planner.terminal })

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

/** Send, then "Send N answers" in the confirmation, when one opens (F2, F5). */
function send(form: HTMLElement, name: string) {
  fireEvent.click(within(form).getByRole('button', { name }))
  const confirm = screen.queryByRole('dialog', { name: 'Send your answers to the planner?' })
  if (confirm) fireEvent.click(within(confirm).getByRole('button', { name: /^Send \d+ answers?$/ }))
}

describe('answering the planner in the Plan tab, one question at a time (#173, #171)', () => {
  test('RSU6 sends repository confirmation to the S8 question', async () => {
    const p = plan()
    p.waitingFor = { kind: 'answers', step: 'S8', approval: null, outputs: [] }
    p.questions = [{ id: 'F-02', step: 'S8', text: 'Confirm visibility', options: ['Public org/plant'], status: 'open' }]
    const sent = serve(() => ({ plans: [entry(p)], starting: [] }))
    const form = await openForm()
    fireEvent.click(within(form).getByRole('button', { name: 'Public org/plant' }), { detail: 1 })
    send(form, 'Send 1 answer to the planner')
    await waitFor(() => expect(sent[0]?.body).toMatchObject({ replies: [{ kind: 'answer', target: 'F-02', text: 'Public org/plant' }] }))
  })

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
    expect(within(list).getByText('Your turn: answer 4 questions')).toBeDefined()
    expect(within(list).queryByText(/terminal/)).toBeNull()

    fireEvent.click(within(list).getByRole('button', { name: 'Answer questions' }))
    const form = await screen.findByRole('form', { name: 'Answer the planner\'s questions' })

    expect(within(form).getByText('Question 1 of 4')).toBeDefined()
    expect(within(form).getByText(plan().questions[6].text)).toBeDefined()
    for (const option of ['iPhone only', 'iPhone and iPad', 'iPhone, iPad and web']) expect(within(form).getByRole('button', { name: option })).toBeDefined()
  })

  test('PIF5 selecting part of a suggestion preserves both selection and draft', async () => {
    serve(() => ({plans:[entry(plan())], starting:[]}))
    const form = await openForm()
    fireEvent.change(field(form), {target:{value:'my draft'}})
    const chip = within(form).getByRole('button', {name:'iPhone and iPad'})
    const selection = window.getSelection()!
    const range = document.createRange()
    range.setStart(chip.firstChild!, 0)
    range.setEnd(chip.firstChild!, 6)
    selection.removeAllRanges()
    selection.addRange(range)
    try {
      fireEvent.click(chip, {detail:1})
      expect(field(form).value).toBe('my draft')
      expect(selection.toString()).toBe('iPhone')
      fireEvent.click(chip, {detail:0})
      expect(field(form).value).toBe('iPhone and iPad')
    } finally { selection.removeAllRanges() }
  })

  test('picking an option fills the answer, which Simon can still edit (A2)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()

    fireEvent.click(within(form).getByRole('button', { name: 'iPhone and iPad' }), {detail:1})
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

    send(form, 'Send 3 answers to the planner')

    expect(await screen.findByText(/Sent 3 answers\./)).toBeDefined()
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
    send(form, 'Send 1 answer to the planner')

    expect(await screen.findByText('Saved. Its planner has ended: start it again to read them.')).toBeDefined()
  })

  test('CP7: a plan with no recorded planner says, after Send, how to connect it; never that it was sent', async () => {
    const unknown = "Saved. Switchboard does not know this plan's planner: connect it from the plan's card."
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(202, { sent: 1, notice: 'plannerUnknown', message: unknown }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    send(form, 'Send 1 answer to the planner')

    expect((await screen.findByText(unknown)).getAttribute('role')).toBe('status')
    expect(screen.queryByText(/Sent 1 answer/)).toBeNull()
  })

  test('a refused send says why and keeps every answer (A9)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(409, { error: 'the plan has moved on: reload it' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })

    send(form, 'Send 1 answer to the planner')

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
    send(form, 'Send 1 answer to the planner')
    expect(within(form).getByText('The planner changed the plan since you wrote these answers. Check them, then send again.')).toBeDefined() // R24: checked first.
    expect(sent).toEqual([])
    send(form, 'Send 1 answer to the planner')
    await screen.findByText(/Sent 1 answer\./)
    expect(sent[0].body).toEqual({ revision: 8, replies: [{ kind: 'answer', target: 'Q-08', text: 'Yes' }] })
    vi.useRealTimers()
  })

  test.each([
    ['Yes, they are done', null, { kind: 'followUpsDone', target: 'S4', text: null }],
    ['Ask one more question', 'What about offline play?', { kind: 'moreFollowUps', target: 'S4', text: 'What about offline play?' }],
  ])('PTC6 when the follow-up questions may end, Simon says so in the Plan tab: %s (A7)', async (choice, text, reply) => {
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

    const card = await screen.findByRole('article')
    expect(card.textContent).not.toMatch(/Sent [0-9]+ answer/)
    expect(card.textContent).toContain(text ? 'You asked for another question' : 'You finished the follow-up questions')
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
    expect(within(list).getByText(/Your turn: answer 3 questions/)).toBeDefined()
    expect(within(list).getByText("1 answer sent, waiting for the planner")).toBeDefined()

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

    send(form, 'Send 1 answer to the planner')
    expect(within(form).getByText('The planner changed the plan since you wrote these answers. Check them, then send again.')).toBeDefined()
    expect(sent).toEqual([])
    send(form, 'Send 1 answer to the planner')

    await screen.findByText(/Sent 1 answer\./)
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
    send(form, 'Send 1 answer to the planner')

    expect(await screen.findByText('Saved. The planner is told once it finishes what it is doing.')).toBeDefined()
    expect(screen.queryByText(/Sent 1 answer\./)).toBeNull()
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

// Simon, 2026-12-17: "When an answer is given, the next button should be highlighted. Clicking the Send answers to the
// planner button should open a pop up asking if all questions have been answered with the ability to go back to the
// questions or proceed." Rules F1–F7 in .artifacts/rules-answer-flow.md, shown to Simon before these tests.
describe('the answer form shows the way (F1–F7)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  const lit = (form: HTMLElement) => within(form).getAllByRole('button').filter((b) => /\bbg-accent\b/.test(b.className)).map((b) => b.textContent)
  const sendButton = (form: HTMLElement) => within(form).getByRole('button', { name: /^Send \d+ answers? to the planner$/ })

  test.each([
    ['nothing is given', () => {}, []],
    ['an option is picked', (form: HTMLElement) => fireEvent.click(within(form).getAllByRole('button', { pressed: false })[0]), ['Next']],
    ['an answer is typed', (form: HTMLElement) => fireEvent.change(field(form), { target: { value: 'Web' } }), ['Next']],
    ['it is marked not applicable, with a reason', (form: HTMLElement) => {
      fireEvent.click(within(form).getByRole('button', { name: 'Not applicable' }))
      fireEvent.change(field(form), { target: { value: 'No backend' } })
    }, ['Next']],
  ])('on a question that is not the last, when %s, only the right button is highlighted (F1)', async (_, give, expected) => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    give(form)
    expect(lit(form)).toEqual(expected)
  })

  test('on the last question, once answered, Send is the one highlighted button (F1)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    for (let i = 0; i < 3; i++) fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    expect(within(form).getByText('Question 4 of 4')).toBeDefined()
    expect(lit(form)).toEqual([])
    fireEvent.change(field(form), { target: { value: 'Yes' } })
    expect(lit(form)).toEqual(['Send 4 answers to the planner'])
  })

  test('Send asks first, counts what is and is not answered, and sends nothing yet (F2, F3, boundary a)', async () => {
    const sent = serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))

    fireEvent.click(sendButton(form))

    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })
    expect(confirm.getAttribute('aria-modal')).toBe('true')
    expect(within(confirm).getByText('2 questions are not answered yet.')).toBeDefined()
    expect(within(confirm).getByText('1 answered · 1 later · 2 not answered yet, of 4')).toBeDefined()
    expect(within(confirm).queryByText(/Q-0|Which/)).toBeNull() // Counts only, never the agent's text (boundary b).
    expect(sent).toEqual([])
    expect(localStorage.length).toBe(1)
  })

  test('with every question answered, the confirmation says so (F3)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    for (let i = 0; i < 3; i++) fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    fireEvent.change(field(form), { target: { value: 'Yes' } })

    fireEvent.click(sendButton(form))

    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })
    expect(within(confirm).getByText('Every question has an answer.')).toBeDefined()
    expect(within(confirm).getByText('1 answered · 3 later, of 4')).toBeDefined()
  })

  test.each([
    ['Back to the questions', (confirm: HTMLElement) => fireEvent.click(within(confirm).getByRole('button', { name: 'Back to the questions' }))],
    ['Escape', (confirm: HTMLElement) => fireEvent.keyDown(confirm, { key: 'Escape' })],
    ['a click outside it', () => { fireEvent.mouseDown(screen.getByTestId('send-confirm-backdrop')); fireEvent.click(screen.getByTestId('send-confirm-backdrop')) }],
  ])('%s closes it, sends nothing, keeps every answer and shows the first question not answered yet (F4, F6)', async (_, leave) => {
    const sent = serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    expect(within(form).getByText('Question 4 of 4')).toBeDefined()
    fireEvent.click(sendButton(form))

    leave(screen.getByRole('dialog', { name: 'Send your answers to the planner?' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(sent).toEqual([])
    expect(within(form).getByText('Question 4 of 4')).toBeDefined() // Q-10 is the only one not answered yet.
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Back' }))
    expect(field(form).value).toBe('Web')
  })

  test('Enter in the confirmation never sends on its own; only its Send button does, once (F6, boundary f)', async () => {
    let release: () => void = () => {}
    const sent = serve(() => ({ plans: [entry(plan())], starting: [] }), () => new Promise((done) => { release = () => done(answer(201, { sent: 1, notice: 'sent' })) }) as never)
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })

    fireEvent.keyDown(confirm, { key: 'Enter' })
    expect(sent).toEqual([])
    const go = within(confirm).getByRole('button', { name: 'Send 1 answer' })
    fireEvent.click(go)
    fireEvent.click(go)
    await act(async () => release())

    expect(await screen.findByText(/Sent 1 answer\./)).toBeDefined()
    expect(sent).toHaveLength(1)
  })

  test('a refused send closes the confirmation, says why and keeps every answer (boundary c, e)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(409, { error: 'the plan has moved on: reload it' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })

    send(form, 'Send 1 answer to the planner')

    expect(await within(form).findByText('the plan has moved on: reload it')).toBeDefined()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(field(form).value).toBe('Web')
  })

  test('focus moves into the confirmation and returns to Send when it closes (F7)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })

    expect(document.activeElement).toBe(within(confirm).getByRole('button', { name: 'Back to the questions' }))
    fireEvent.keyDown(within(confirm).getByRole('button', { name: 'Send 1 answer' }), { key: 'Tab' })
    expect(confirm.contains(document.activeElement)).toBe(true)
    fireEvent.keyDown(confirm, { key: 'Escape' })
    expect(document.activeElement).toBe(sendButton(form))
  })

  // Local review, 2026-12-17: F8–F12.
  const later = () => { const p = plan(); p.questions.find((q) => q.id === 'Q-08')!.status = 'later'; return p }

  test('a question the plan already holds as later, with nothing new, counts as not answered yet and lights nothing (F8)', async () => {
    serve(() => ({ plans: [entry(later())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    expect(within(form).getByText('Question 2 of 4')).toBeDefined()
    expect(lit(form)).toEqual([])

    fireEvent.click(sendButton(form))

    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })
    expect(within(confirm).getByText('1 answered · 3 not answered yet, of 4')).toBeDefined()
    expect(within(confirm).getByRole('button', { name: 'Send 1 answer' })).toBeDefined()
  })

  test('a plan that changes while the confirmation is open is noticed on its Send: nothing sent (F9)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = plan()
    const sent = serve(() => ({ plans: [entry(current)], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    current = { ...plan(), revision: 8 }
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    const confirm = screen.queryByRole('dialog', { name: 'Send your answers to the planner?' })
    if (confirm) fireEvent.click(within(confirm).getByRole('button', { name: 'Send 1 answer' }))

    expect(within(form).getByText('The planner changed the plan since you wrote these answers. Check them, then send again.')).toBeDefined()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(sent).toEqual([])
    vi.useRealTimers()
  })

  test('after a failed send, focus is back on Send (F10)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => answer(409, { error: 'the plan has moved on: reload it' }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })

    send(form, 'Send 1 answer to the planner')

    await within(form).findByText('the plan has moved on: reload it')
    await waitFor(() => expect(document.activeElement).toBe(sendButton(form)))
  })

  test('Escape and Tab work wherever focus is, and the form behind cannot be reached (F11)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })

    expect(form.hasAttribute('inert')).toBe(true)
    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(document.body, { key: 'Tab' })
    expect(confirm.contains(document.activeElement)).toBe(true)
    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(form.hasAttribute('inert')).toBe(false)
  })

  test('while the answers are being sent, the confirmation cannot be dismissed (F12)', async () => {
    let release: () => void = () => {}
    serve(() => ({ plans: [entry(plan())], starting: [] }), () => new Promise((done) => { release = () => done(answer(201, { sent: 1, notice: 'sent' })) }) as never)
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })
    fireEvent.click(within(confirm).getByRole('button', { name: 'Send 1 answer' }))

    expect((within(confirm).getByRole('button', { name: 'Back to the questions' }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.keyDown(document.body, { key: 'Escape' })
    const backdrop = screen.getByTestId('send-confirm-backdrop')
    fireEvent.mouseDown(backdrop)
    fireEvent.click(backdrop)
    expect(screen.getByRole('dialog', { name: 'Send your answers to the planner?' })).toBeDefined()
    await act(async () => release())
    expect(await screen.findByText(/Sent 1 answer\./)).toBeDefined()
  })

  test('an outside click counts only when the press also started outside (F12)', async () => {
    serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    const confirm = screen.getByRole('dialog', { name: 'Send your answers to the planner?' })

    fireEvent.mouseDown(within(confirm).getByText('Send your answers to the planner?'))
    fireEvent.click(screen.getByTestId('send-confirm-backdrop'))
    expect(screen.getByRole('dialog', { name: 'Send your answers to the planner?' })).toBeDefined()
  })

  test('a question answered elsewhere while the confirmation is open: it follows, and closes when nothing is left (F13, boundary f)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = plan()
    const sent = serve(() => ({ plans: [entry(current)], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(sendButton(form))
    expect(screen.getByRole('dialog', { name: 'Send your answers to the planner?' })).toBeDefined()

    current = plan()
    current.questions.find((q) => q.id === 'Q-07')!.status = 'answered'
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(screen.queryByRole('button', { name: /^Send 0 answers?$/ })).toBeNull()
    expect(sent).toEqual([])
    vi.useRealTimers()
  })

  test('the confirmation\'s "Send N answers" sends exactly those N replies (F5)', async () => {
    const sent = serve(() => ({ plans: [entry(plan())], starting: [] }))
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Later' }))
    fireEvent.click(sendButton(form))

    fireEvent.click(within(screen.getByRole('dialog', { name: 'Send your answers to the planner?' })).getByRole('button', { name: 'Send 2 answers' }))

    await screen.findByText(/Sent 2 answers\./)
    expect(sent[0].body).toEqual({ revision: 7, replies: [{ kind: 'answer', target: 'Q-07', text: 'Web' }, { kind: 'later', target: 'Q-08', text: null }] })
  })
})

test('PTC6 PTC9 PTC16 partial send returns focus to the card and offers only remaining questions', async () => {
  try {
    const current = entry(plan())
    serve(() => ({ plans: [current] }), () => {
      current.sent = ['Q-07']
      return answer(201, { sent: 1, notice: 'sent' })
    })
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    send(form, 'Send 1 answer to the planner')
    const row = await screen.findByRole('article')
    expect(document.activeElement).toBe(row)
    expect(row.textContent).toContain('Sent 1 answer.')
    expect(row.textContent).toContain('Your turn: answer 3 questions')
    expect(row.textContent).not.toContain('Nothing to do')
    expect(row.textContent).not.toContain("Planner working")
    expect(row.querySelector(".motion-safe\\:animate-spin")).toBeNull()
    expect(within(row).getByRole('button', { name: 'Answer questions' })).toBeDefined()
  } finally { cleanup(); vi.unstubAllGlobals(); localStorage.clear() }
})

test('PTC6 PTC12 a complete round tells me when to look for follow-ups without waiting for a refresh', async () => {
  try {
    const current = plan()
    current.questions = current.questions.filter(q => q.id === 'Q-07')
    const state = entry(current)
    serve(() => ({plans: [state]}), () => {
      state.sent = ['Q-07']
      return answer(201, {sent: 1, notice: 'sent'})
    })
    const form = await openForm()
    fireEvent.change(field(form), { target: { value: 'Web' } })
    send(form, 'Send 1 answer to the planner')
    const row = await screen.findByRole('article')
    expect(row.textContent).toContain('Sent 1 answer.')
    expect(row.textContent).toMatch(/follow-up.*next step/i)
    expect(row.textContent).toContain('Nothing to do now')
    expect(screen.getByRole('tab', {name:'Plan'})).toBeDefined()
    expect(within(row).queryByRole('button', {name:'Answer questions'})).toBeNull()
    expect(row.querySelector('.motion-safe\\:animate-spin')).toBeTruthy()
  } finally { cleanup(); vi.unstubAllGlobals(); localStorage.clear() }
})

test('PTC6 PTC9 two sends before a fresh list arrives retain both targets but count only the latest batch', async () => {
  try {
    const current = entry(plan())
    const posted = serve(() => ({plans:[current]}))
    const form = await openForm()
    fireEvent.change(field(form), { target:{value:'Web'} })
    send(form,'Send 1 answer to the planner')
    const card = await screen.findByRole('article')
    fireEvent.click(within(card).getByRole('button',{name:'Answer questions'}))
    const next = await screen.findByRole('form')
    expect(next.textContent).toContain(current.plan.questions[7].text)
    fireEvent.change(field(next),{target:{value:'Yes'}})
    send(next,'Send 1 answer to the planner')
    const updated = await screen.findByRole('article')
    expect(posted).toHaveLength(2)
    expect(updated.textContent).toContain('Sent 1 answer.')
    expect(updated.textContent).toContain('Your turn: answer 2 questions')
  } finally { cleanup(); vi.unstubAllGlobals(); localStorage.clear() }
})
