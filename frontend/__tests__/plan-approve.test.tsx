import { PlanList } from '../app/_plan/PlanList'
import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanRefreshMs, PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import type { PlanEntry, PlanState, WorkflowSummary } from '../app/_plan/api'
// Contract fixtures: revision 31, waiting for A1 with output "stack-review"; and its stack review (9 layers, 8 facts).
import waitingForA1 from '../../test/fixtures/plan/good/plant-care-a1/plan.json'
import stackReview from '../../test/fixtures/plan/good/plant-care-a1/stack-review.json'
import waitingForA2 from '../../test/fixtures/plan/good/plant-care-a2/plan.json'
import hostileReview from '../../test/fixtures/plan/stack-review/hostile.json'
import standard from '../../test/fixtures/plan/workflows/standard-1.json'

// Simon, 2026-12-17: "Plan tab first, no more terminal approvals." Rules APU1–APU18 in
// docs/rules/APU-plan-approvals-ui.md, approved by Simon before these tests.
const workflow: WorkflowSummary = {
  name: standard.name,
  version: standard.version,
  steps: standard.steps.map(({ id, name }) => ({ id, name })),
  approvals: standard.approvals.map(({ id, step, what }) => ({ id, step, what })),
}
type Review = typeof stackReview
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
const a1 = () => structuredClone(waitingForA1) as unknown as PlanState
const entry = (plan: PlanState, sent: string[] = []): PlanEntry => ({ plan, workflow, sent })
const reviewOf = (review: unknown = stackReview, revision = 31) => ({ output: { id: 'stack-review', title: 'Plant care — stack review', kind: 'stackReview', parts: [] }, revision, review })
const ReviewUrl = '/api/plans/plant-care/outputs/stack-review'
const RepliesUrl = '/api/plans/plant-care/replies'

function Overview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return null
}

type Reply = ReturnType<typeof answer> | Promise<ReturnType<typeof answer>>
/** The server: the plans as `plans()` says on each read, the review as `review()` says, every POST recorded and answered by `reply`. */
function serve(plans: () => PlanEntry[], { review = () => answer(200, reviewOf()), reply = () => answer(201, { sent: 1, notice: 'sent' }) }: {
  review?: () => Reply; reply?: () => Reply
} = {}) {
  const posted: { url: string; body: { revision: number; replies: { kind: string; target: string; text: string | null }[] } }[] = []
  const reads: string[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const method = init.method ?? 'GET'
    if (url === '/api/plans' && method === 'GET') return answer(200, { plans: plans(), starting: [] })
    if (method === 'GET') {
      reads.push(url)
      return url === ReviewUrl || url === '/api/plans/plant-care/outputs/backlog' || url === '/api/plans/plant-care/outputs/adrs' || url === '/api/plans/plant-care/outputs/prd' ? review() : answer(404, { error: 'not here' })
    }
    posted.push({ url, body: JSON.parse(String(init.body)) })
    return reply()
  }))
  return { posted, reads }
}

async function showList() {
  render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  return screen.findByRole('list', { name: 'Plans' })
}

/** Opens the review of A1 from its row and waits for the table. */
async function openReview() {
  const list = await showList()
  fireEvent.click(within(list).getByRole('button', { name: 'Review A1' }))
  const view = await screen.findByRole('region', { name: 'Stack review for A1' })
  await within(view).findByRole('table', { name: 'Stack review' })
  return view
}

const rowOf = (view: HTMLElement, label: string) => within(view).getByRole('rowheader', { name: label }).closest('tbody') as HTMLElement
const dialog = (name: string) => screen.getByRole('dialog', { name })
const button = (scope: HTMLElement, name: string) => within(scope).getByRole('button', { name }) as HTMLButtonElement

function requestChanges(view: HTMLElement, comment: string) {
  fireEvent.click(button(view, 'Request changes'))
  fireEvent.change(within(view).getByRole('textbox', { name: 'What should change?' }), { target: { value: comment } })
}

afterEach(() => {
  cleanup()
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('opening the review (APU1, APU2)', () => {
  test('a plan waiting for A1 offers its review here; a PRD offers A2 (APU1)', async () => {
    const a2 = { ...(structuredClone(waitingForA2) as unknown as PlanState), id: 'plant-care-a2' }
    serve(() => [entry(a1()), entry(a2)])
    const list = await showList()
    const cards = within(list).getAllByRole('article')
    const first = cards.find((card) => within(card).queryByText('Approval A1') !== null)!
    const second = cards.find((card) => within(card).queryByText('Approval A2') !== null)!
    expect(first).toBeDefined() // Precondition: both plans are shown, each waiting at its approval.
    expect(second).toBeDefined()

    expect(within(first).getByText(/Your turn: review the tech stack/i)).toBeDefined()
    expect(within(first).getByRole('button', { name: 'Review A1' })).toBeDefined()
    expect(within(second).getByText(/Your turn: review the PRD/)).toBeDefined()
    expect(button(second, 'Review A2')).toBeDefined()
    expect(within(list).queryByText(/terminal/i)).toBeNull()
  })

  test.each([
    ['A1 whose output is not a stack review', 'A1', 'document', false],
    ['another approval whose output is a stack review', 'A3', 'stackReview', false],
  ])('the button follows the output\'s kind, not the approval: %s (APU1)', async (_, approval, kind, offered) => {
    const plan = a1()
    const loose = plan as unknown as { outputs: { id: string; kind: string }[]; waitingFor: { approval: string; outputs: string[] } }
    loose.outputs[0] = { ...loose.outputs[0], id: 'tech-review', kind }
    loose.waitingFor = { ...loose.waitingFor, approval, outputs: ['tech-review'] }
    serve(() => [entry(plan)])
    const list = await showList()
    const card = within(list).getAllByRole('article').find((item) => within(item).queryByText(`Approval ${approval}`) !== null)!
    expect(card).toBeDefined() // Precondition: shown, waiting at that approval.

    expect(within(card).queryByRole('button', { name: `Review ${approval}` }) !== null).toBe(offered)
    expect(within(card).getByText(offered ? /Your turn: review the tech stack/i : 'This approval cannot be given here yet.')).toBeDefined()
  })

  test('an approval that names a stack review and another output cannot be given here (APU1)', async () => {
    const plan = a1()
    const loose = plan as unknown as { outputs: { id: string; kind: string; step: string }[]; waitingFor: { approval: string; outputs: string[] } }
    loose.outputs.push({ ...loose.outputs[0], id: 'instruction-changes', kind: 'document', title: 'Instruction changes' } as never)
    loose.waitingFor = { ...loose.waitingFor, approval: 'A7', outputs: ['stack-review', 'instruction-changes'] }
    serve(() => [entry(plan)])
    const list = await showList()
    const card = within(list).getAllByRole('article').find((item) => within(item).queryByText('Approval A7') !== null)!
    expect(card).toBeDefined() // Precondition: shown, waiting at A7.

    expect(within(card).getByText('This approval cannot be given here yet.')).toBeDefined()
    expect(within(card).queryByRole('button', { name: /^Review/ })).toBeNull()
  })

  test('an approval that names two stack reviews cannot be given here: only one is ever shown (APU1)', async () => {
    const plan = a1()
    const loose = plan as unknown as { outputs: { id: string; kind: string; step: string }[]; waitingFor: { approval: string; outputs: string[] } }
    loose.outputs.push({ ...loose.outputs[0], id: 'stack-review-2', title: 'Second stack review' } as never)
    loose.waitingFor = { ...loose.waitingFor, outputs: ['stack-review', 'stack-review-2'] }
    serve(() => [entry(plan)])
    const list = await showList()
    const card = within(list).getAllByRole('article').find((item) => within(item).queryByText('Approval A1') !== null)!
    expect(card).toBeDefined() // Precondition: shown, waiting at A1.
    expect(loose.outputs.filter((output) => output.kind === 'stackReview')).toHaveLength(2) // Both are stack reviews.

    expect(within(card).getByText('This approval cannot be given here yet.')).toBeDefined()
    expect(within(card).queryByRole('button', { name: /^Review/ })).toBeNull()
  })

  test('the review is read from the server when it opens, and says it is loading meanwhile (APU2)', async () => {
    let release: () => void = () => {}
    const { reads } = serve(() => [entry(a1())], { review: () => new Promise((done) => { release = () => done(answer(200, reviewOf())) }) })
    const list = await showList()
    expect(reads).toEqual([]) // Not read before it is opened.

    fireEvent.click(within(list).getByRole('button', { name: 'Review A1' }))
    const view = await screen.findByRole('region', { name: 'Stack review for A1' })

    expect(within(view).getByText('Loading the stack review…')).toBeDefined()
    expect(within(view).queryByRole('button', { name: 'Approve A1' })).toBeNull()
    expect(reads).toEqual([ReviewUrl])
    await act(async () => release())
    expect(await within(view).findByRole('table', { name: 'Stack review' })).toBeDefined()
    expect(within(view).queryByText('Loading the stack review…')).toBeNull()
  })

  test.each([
    [409, 'This stack review could not be read.'],
    [409, 'Fact 2 has a source that must not be an IP address.'],
    [404, 'This plan is no longer there. Reload the page.'],
  ])('a refusal (%i) shows the server\'s sentence as it is, with Back to plans, and nothing of the review (APU2)', async (status, sentence) => {
    serve(() => [entry(a1())], { review: () => answer(status, { error: sentence }) })
    const list = await showList()
    fireEvent.click(within(list).getByRole('button', { name: 'Review A1' }))
    const view = await screen.findByRole('region', { name: 'Stack review for A1' })

    expect(await within(view).findByText(sentence)).toBeDefined()
    expect(within(view).queryByRole('table')).toBeNull()
    expect(within(view).queryByRole('button', { name: 'Approve A1' })).toBeNull()
    fireEvent.click(button(view, 'Back to plans'))
    expect(await screen.findByRole('list', { name: 'Plans' })).toBeDefined()
  })
})

describe('the review (APU3–APU6)', () => {
  test('the top names the approval, what it is for, and the standard the review was made against (APU3)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()

    expect(within(view).getByRole('heading', { name: 'Plant care — stack review' })).toBeDefined()
    expect(within(view).getByText(/Review the tech stack/i)).toBeDefined()
    const made = within(view).getByText(/Made against/)
    expect(made.textContent).toContain('~/.codex/AGENTS.md')
    expect(made.textContent).toContain('11. Preferred technology stack')
    expect(made.textContent).toMatch(/read Dec 1[45], 2026, \d{2}:\d{2}/)
  })

  test('one comparison per layer, in the review\'s order, with its proposal, choice, ADR, reason, questions, alternatives and facts (APU4)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()
    const table = within(view).getByRole('table', { name: 'Stack review' })

    const labels = within(table).getAllByRole('rowheader').map((cell) => cell.textContent)
    expect(labels).toEqual(stackReview.layers.map((layer) => layer.label))

    const keep = rowOf(view, 'Language and runtime')
    expect(within(table).getAllByRole('columnheader').map(h => h.textContent)).toEqual([
      'Technology layer', 'Standard technology', 'Recommended technology', 'Recommendation',
    ])
    expect(within(keep).getByText('Use standard')).toBeDefined()
    const details = keep.querySelector('details')!
    expect(details.open).toBe(false)
    fireEvent.click(within(keep).getByText('Why this recommendation?'))
    expect(details.open).toBe(true)
    expect(within(keep).getByText('An iPhone app with a small backend (Q-07, Q-13)')).toBeDefined()
    // PSR1 PSR2 Both older and improved planner output use the recorded questions.
    expect(within(keep).getAllByText(stackReview.layers[0].standard)).toHaveLength(2)
    for (const index of [6,12]) expect(keep.textContent).toContain(waitingForA1.questions[index].text)
    expect(keep.textContent!.indexOf(waitingForA1.questions[6].text)).toBeLessThan(keep.textContent!.indexOf(waitingForA1.questions[12].text))
    expect(keep.textContent).not.toContain('Based on Q-07')
    expect(within(keep).getByText('Kotlin Multiplatform')).toBeDefined()
    expect(within(keep).getByText('For: Familiar to many developers')).toBeDefined()
    expect(within(keep).getByText('Against: Outside the standard; a second toolchain to maintain')).toBeDefined()
    expect(within(keep).getByText('.NET 10 is supported until November 2028')).toBeDefined()
    expect(within(keep).getByText('https://learn.microsoft.com/dotnet/core/releases-and-support')).toBeDefined()
    expect(within(keep).getByText('checked Dec 14, 2026')).toBeDefined()

    const change = rowOf(view, 'Frontend or mobile')
    expect(within(change).getByText('Use alternative')).toBeDefined()
    expect(within(change).getByText('SwiftUI only')).toBeDefined()
    expect([...change.querySelectorAll('td')].slice(0, 2).map(c => c.textContent)).toEqual(['SwiftUI; Next.js for web', 'SwiftUI only'])
    expect(within(change).getByText('ADR: Plant care ships no web front end')).toBeDefined()
    expect(within(rowOf(view, 'AI and agent frameworks')).getByText('Not required')).toBeDefined()
    const unused = rowOf(view, 'AI and agent frameworks')
    expect(unused.textContent).toContain(stackReview.layers[8].reason)
    expect(unused.querySelectorAll('td')[1].textContent).toBe('—')

    // Each fact sits in its own layer's row, and nowhere else.
    const shown = stackReview.facts.filter((fact) => within(rowOf(view, labelOf(fact.layer))).queryByText(fact.fact) !== null)
    expect(shown).toHaveLength(stackReview.facts.length)
    expect(within(view).getAllByText(/^checked [A-Z][a-z]{2} \d{1,2}, \d{4}$/)).toHaveLength(stackReview.facts.length)
  })

  test('PSR1 PSR2 PSR3 legacy labels, missing references and the exact submitted review', async () => {
    vi.useFakeTimers({shouldAdvanceTime:true})
    const review = structuredClone(stackReview)
    const layer = review.layers[2]
    layer.adr = 'ADR: ADR: Use a native app'
    layer.basedOn = ['Q-07','F-99']
    const plan = a1()
    plan.questions[6].text = '<img src=x> Which device?'
    let current = plan
    serve(() => [entry(current)], {review: () => answer(200, reviewOf(current === plan ? review : stackReview))})
    const view = await openReview()
    const check = () => {
      const legend = within(view).getByText(/standard technology stack.*Approving A1.*technology choices/i)
      expect(legend.compareDocumentPosition(within(view).getByRole('table')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
      const row = rowOf(view, 'Frontend or mobile')
      expect(within(row).getByText('ADR: Use a native app')).toBeDefined()
      expect(row.textContent).toContain(plan.questions[6].text)
      expect(row.querySelector('img')).toBeNull()
      expect(row.textContent).toMatch(/question unavailable.*F-99/i)
    }
    check()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
    const expand = await within(view).findByRole('button', {name:'Show the stack review you approved'})
    current = a1()
    current.revision++
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    fireEvent.click(expand)
    check()
    expect(within(view).queryByRole('button', {name:/Approve A1|Request changes|Send/})).toBeNull()
    expect(within(view).queryByRole('textbox')).toBeNull()
  })

  test.each(['missing','refused'])('PSR3 the visible review keeps its question text when a refresh is %s', async mode => {
    vi.useFakeTimers({shouldAdvanceTime:true})
    const original = a1()
    let rows = [entry(original)]
    serve(() => rows, {review: () => rows[0]?.plan === original ? answer(200, reviewOf()) : answer(404, {})})
    const view = await openReview()
    const newer = a1()
    newer.revision++
    newer.questions[6].text = 'Changed after the review'
    rows = mode === 'missing' ? [] : [entry(newer)]
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    expect(rowOf(view, 'Frontend or mobile').textContent).toContain(original.questions[6].text)
  })

  test('each fact is shown in its own layer\'s row, whatever the order of the facts (APU4)', async () => {
    const review: Review = structuredClone(stackReview)
    const fact = (layer: string, text: string) => ({ ...stackReview.facts[0], layer, fact: text })
    // Not in layer order; two in "backend"; none in "Language and runtime" or "AI and agent frameworks".
    review.facts = [fact('testing', 'Fact T'), fact('backend', 'Fact B1'), fact('data-storage', 'Fact D'), fact('backend', 'Fact B2')]
    serve(() => [entry(a1())], { review: () => answer(200, reviewOf(review)) })
    const view = await openReview()

    const factsIn = (label: string) => within(rowOf(view, label)).queryAllByText(/^Fact [A-Z]\d?$/).map((item) => item.textContent)
    expect(factsIn('Backend')).toEqual(['Fact B1', 'Fact B2'])
    expect(factsIn('Testing')).toEqual(['Fact T'])
    expect(factsIn('Data and storage')).toEqual(['Fact D'])
    expect(factsIn('Language and runtime')).toEqual([])
    expect(factsIn('AI and agent frameworks')).toEqual([])
  })

  test('standard changes the review proposes are listed after the rows (APU4)', async () => {
    const review: Review = structuredClone(stackReview)
    ;(review.standardChanges as { layer: string; proposal: string }[]).push({ layer: 'data-storage', proposal: 'Allow Table Storage for small apps' })
    serve(() => [entry(a1())], { review: () => answer(200, reviewOf(review)) })
    const view = await openReview()

    const changes = within(view).getByRole('list', { name: 'Changes to the standard' })
    expect(within(changes).getAllByRole('listitem').map((item) => item.textContent)).toEqual(['Data and storage: Allow Table Storage for small apps'])
    // After the rows: the table comes first in the document.
    const table = within(view).getByRole('table', { name: 'Stack review' })
    expect(table.compareDocumentPosition(changes) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  test('every string of a hostile review is shown as text: no element is made from it and no source is a link (APU5)', async () => {
    expect(JSON.stringify(hostileReview)).toContain('<script>alert(1)</script>') // Precondition: the sample is hostile.
    expect(JSON.stringify(hostileReview)).toContain('<img src=x onerror=alert(1)>')
    serve(() => [entry(a1())], { review: () => answer(200, reviewOf(hostileReview)) })
    const view = await openReview()

    expect(within(view).getByText((text) => text.includes('<script>alert(1)</script>'))).toBeDefined()
    expect(within(view).getByText('For: <img src=x onerror=alert(1)>')).toBeDefined()
    expect(view.querySelectorAll('script, img, a, iframe, object, embed')).toHaveLength(0)
    expect([...view.querySelectorAll('*')].filter((element) => [...element.attributes].some((attribute) => attribute.name.startsWith('on')))).toHaveLength(0)
  })

  test('wide content scrolls inside the review, and only the tab\'s own colours are used (APU6)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()
    const table = within(view).getByRole('table', { name: 'Stack review' })

    const box = table.closest('.overflow-x-auto')
    expect(box).not.toBeNull()
    expect(view.contains(box)).toBe(true)
    const palette = 'slate|gray|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose'
    const prefixes = 'bg|text|border(?:-[xytrbl])?|ring|ring-offset|fill|stroke|outline|divide|decoration|caret|accent|from|via|to|shadow|placeholder'
    const fixed = new RegExp('^(?:[a-z0-9-]+:)*(?:' + prefixes + ')-(?:(?:' + palette + ')-\\d+|white|black|\\[(?:#|rgb|hsl|oklch|oklab|lab|color:)[^\\]]*\\])(?:/\\d+)?$')
    // Precondition: the check catches what it is for, and lets the tab's own tokens through.
    for (const wrong of ['text-emerald-700', 'bg-amber-100/50', 'bg-[#fff]', 'text-[#333]', 'dark:ring-rose-500', 'bg-white', 'border-t-slate-200']) expect(fixed.test(wrong)).toBe(true)
    for (const own of ['bg-surface', 'text-attn', 'bg-attn-tint', 'border-line', 'text-muted', 'bg-ok/40', 'text-[13px]', 'border', 'text-xs']) expect(fixed.test(own)).toBe(false)

    const used = [...view.querySelectorAll('*')].flatMap((element) => (element.getAttribute('class') ?? '').split(/\s+/))
    expect(used.filter((name) => fixed.test(name))).toEqual([])
    expect([...view.querySelectorAll('[style]')].filter((element) => /color|background/.test(element.getAttribute('style') ?? ''))).toHaveLength(0)
  })
})

describe('deciding (APU7–APU10)', () => {
  test('Approve A1 asks first, then sends one approval for the revision Simon was shown (APU7, APU13)', async () => {
    const { posted } = serve(() => [entry(a1())])
    const view = await openReview()

    fireEvent.click(button(view, 'Approve A1'))
    const ask = dialog('Approve the stack review?')
    expect(within(ask).getByText('This confirms the technology choices for the PRD.')).toBeDefined()
    expect(button(ask, 'Cancel')).toBeDefined()
    expect(posted).toEqual([]) // Nothing before Simon confirms (APU13).

    fireEvent.click(button(ask, 'Approve'))
    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0]).toEqual({ url: RepliesUrl, body: { revision: 31, replies: [{ kind: 'approve', target: 'A1', text: null }] } })
  })

  test('Cancel closes the question and sends nothing (APU7, APU13)', async () => {
    const { posted } = serve(() => [entry(a1())])
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Cancel'))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(posted).toEqual([])
  })

  test('a new revision still waiting for A1: the dialog closes, nothing is sent, the review is read again and says so; the next send carries the new revision (APU19, APU13)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a1()
    let review: Review = stackReview
    let readRevision = 31
    const { posted, reads } = serve(() => [entry(current)], { review: () => answer(200, reviewOf(review, readRevision)) })
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    expect(dialog('Approve the stack review?')).toBeDefined()
    expect(reads).toEqual([ReviewUrl]) // Precondition: read once so far.

    current = a1()
    current.revision = 32
    review = structuredClone(stackReview)
    review.layers[0] = { ...review.layers[0], reason: 'Updated after the comment' }
    readRevision = 32
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(posted).toEqual([])
    expect(reads).toEqual([ReviewUrl, ReviewUrl])
    expect(await within(view).findByText('The planner updated the plan. This is the review as it is now.')).toBeDefined()
    expect(await within(rowOf(view, 'Language and runtime')).findByText('Updated after the comment')).toBeDefined()

    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].body.revision).toBe(32)
  })

  test('a new revision keeps the comment typed in its box (APU19)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a1()
    let readRevision = 31
    const { posted } = serve(() => [entry(current)], { review: () => answer(200, reviewOf(stackReview, readRevision)) })
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')

    current = a1()
    current.revision = 32
    readRevision = 32
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(await within(view).findByText('The planner updated the plan. This is the review as it is now.')).toBeDefined()
    expect((within(view).getByRole('textbox', { name: 'What should change?' }) as HTMLTextAreaElement).value).toBe('Use Cosmos DB')
    await waitFor(() => expect(button(view, 'Send').disabled).toBe(false))
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(dialog('Request changes to the stack review?'), 'Send request'))
    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].body).toEqual({ revision: 32, replies: [{ kind: 'requestChanges', target: 'A1', text: 'Use Cosmos DB' }] })
  })

  test('the revision sent is the one the server read the review at, not the list\'s (APU13, APB20)', async () => {
    const { posted } = serve(() => [entry(a1())], { review: () => answer(200, reviewOf(stackReview, 33)) })
    const view = await openReview()
    expect(a1().revision).toBe(31) // Precondition: the list says 31; the server read the review at 33.
    expect(rowOf(view, 'Frontend or mobile').textContent).toContain(waitingForA1.questions[6].text) // PSR2

    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))

    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].body.revision).toBe(33)
    fireEvent.click(await within(view).findByRole('button', {name:'Show the stack review you approved'}))
    expect(rowOf(view, 'Frontend or mobile').textContent).toContain(waitingForA1.questions[6].text)
  })

  test('a review answer without the revision it was read at is not shown (APU13, APB20)', async () => {
    const { output, review } = reviewOf()
    serve(() => [entry(a1())], { review: () => answer(200, { output, review }) })
    const list = await showList()
    fireEvent.click(within(list).getByRole('button', { name: 'Review A1' }))
    const view = await screen.findByRole('region', { name: 'Stack review for A1' })

    expect(await within(view).findByText('This stack review could not be read.')).toBeDefined()
    expect(within(view).queryByRole('button', { name: 'Approve A1' })).toBeNull()
  })

  test('a re-read that is refused keeps the last review and the comment, says why, and sends nothing until Read again succeeds (APU19)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a1()
    let refuse = false
    const { posted, reads } = serve(() => [entry(current)], {
      review: () => (refuse ? answer(409, { error: 'The plan changed while it was read. Try again.' }) : answer(200, reviewOf(stackReview, current.revision))),
    })
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')

    current = a1()
    current.revision = 32
    refuse = true
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    const alert = await within(view).findByRole('alert')
    expect(alert.textContent).toBe('The plan changed while it was read. Try again.')
    expect(within(view).getByRole('table', { name: 'Stack review' })).toBeDefined()
    expect((within(view).getByRole('textbox', { name: 'What should change?' }) as HTMLTextAreaElement).value).toBe('Use Cosmos DB')
    expect(button(view, 'Approve A1').disabled).toBe(true)
    expect(button(view, 'Send').disabled).toBe(true)
    expect(within(view).queryByText('The planner updated the plan. This is the review as it is now.')).toBeNull() // The old review is never called the current one.

    refuse = false
    fireEvent.click(button(view, 'Read again'))
    await waitFor(() => expect(button(view, 'Send').disabled).toBe(false))
    expect(reads).toEqual([ReviewUrl, ReviewUrl, ReviewUrl])
    expect(within(view).queryByRole('button', { name: 'Read again' })).toBeNull()
    expect(within(view).getByText('The planner updated the plan. This is the review as it is now.')).toBeDefined() // Said once the new review is shown.
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(dialog('Request changes to the stack review?'), 'Send request'))
    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].body.revision).toBe(32)
  })

  test('another approval with a stack review is read, shown and decided under its own names (APU1, APU2, APU7)', async () => {
    const plan = a1()
    const loose = plan as unknown as { outputs: { id: string; kind: string }[]; waitingFor: { approval: string; outputs: string[] } }
    loose.outputs[0] = { ...loose.outputs[0], id: 'tech-review' }
    loose.waitingFor = { ...loose.waitingFor, approval: 'A5', outputs: ['tech-review'] }
    const posted: { url: string; body: unknown }[] = []
    const reads: string[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      if (url === '/api/plans') return answer(200, { plans: [entry(plan)], starting: [] })
      if ((init.method ?? 'GET') === 'GET') {
        reads.push(url)
        return url === '/api/plans/plant-care/outputs/tech-review' ? answer(200, { ...reviewOf(), output: { ...reviewOf().output, id: 'tech-review' } }) : answer(404, { error: 'This output is no longer there. Reload the page.' })
      }
      posted.push({ url, body: JSON.parse(String(init.body)) })
      return answer(201, { sent: 1, notice: 'sent' })
    }))
    const list = await showList()
    fireEvent.click(within(list).getByRole('button', { name: 'Review A5' }))
    const view = await screen.findByRole('region', { name: 'Stack review for A5' })
    await within(view).findByRole('table', { name: 'Stack review' })

    expect(reads).toEqual(['/api/plans/plant-care/outputs/tech-review'])
    fireEvent.click(button(view, 'Approve A5'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
    await waitFor(() => expect(posted).toHaveLength(1))
    await within(view).findByText('You approved the tech stack')
    expect(view.textContent).not.toMatch(/backlog/i)
    expect(posted[0]).toEqual({ url: RepliesUrl, body: { revision: 31, replies: [{ kind: 'approve', target: 'A5', text: null }] } })
  })

  test('Request changes needs a comment of at most 4,000 characters, counted as the server counts them (APU8, APU14)', async () => {
    const { posted } = serve(() => [entry(a1())])
    const view = await openReview()
    fireEvent.click(button(view, 'Request changes'))
    const box = within(view).getByRole('textbox', { name: 'What should change?' })

    expect(within(view).getByText('0 / 4,000')).toBeDefined()
    expect(button(view, 'Send').disabled).toBe(true)
    fireEvent.change(box, { target: { value: '   ' } })
    expect(button(view, 'Send').disabled).toBe(true)
    // The server counts UTF-16 units: 3,999 letters and a seedling are 4,001, too many.
    fireEvent.change(box, { target: { value: `${'a'.repeat(3999)}🌱` } })
    expect(within(view).getByText('4,001 / 4,000')).toBeDefined()
    expect(button(view, 'Send').disabled).toBe(true)
    fireEvent.change(box, { target: { value: 'a'.repeat(4000) } })
    expect(within(view).getByText('4,000 / 4,000')).toBeDefined()
    expect(button(view, 'Send').disabled).toBe(false)
    expect(posted).toEqual([])
  })

  test('Send asks first, then sends one request for changes with the comment exactly as typed (APU8, APU13, APU14)', async () => {
    const { posted } = serve(() => [entry(a1())])
    const view = await openReview()
    const comment = 'Use Cosmos DB "serverless" instead.\nWhy: <b>queries</b> 🌱'
    requestChanges(view, comment)

    fireEvent.click(button(view, 'Send'))
    const ask = dialog('Request changes to the stack review?')
    expect(posted).toEqual([])
    fireEvent.click(button(ask, 'Send request'))

    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0]).toEqual({ url: RepliesUrl, body: { revision: 31, replies: [{ kind: 'requestChanges', target: 'A1', text: comment }] } })
  })

  test('while sending nothing can be pressed or dismissed; afterwards the view says what happened and the row says it was sent (APU9)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let release: () => void = () => {}
    let sent: string[] = []
    serve(() => [entry(a1(), sent)], { reply: () => new Promise((done) => { release = () => done(answer(201, { sent: 1, notice: 'sent' })) }) })
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    const ask = dialog('Approve the stack review?')
    fireEvent.click(button(ask, 'Approve'))

    const inDialog = within(ask).getAllByRole('button') as HTMLButtonElement[]
    expect(inDialog).toHaveLength(2) // Precondition: Cancel and the confirming button.
    expect(inDialog.every((pressable) => pressable.disabled)).toBe(true)
    expect(button(view, 'Approve A1').disabled).toBe(true)
    expect(button(view, 'Request changes').disabled).toBe(true)
    fireEvent.keyDown(document.body, { key: 'Escape', code: 'Escape' })
    expect(dialog('Approve the stack review?')).toBeDefined()

    sent = ['A1']
    await act(async () => release())
    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()
    fireEvent.click(button(view, 'Back to plans'))
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    const list = await screen.findByRole('list', { name: 'Plans' })
    await waitFor(() => expect(within(list).getByText(/You approved the tech stack/)).toBeDefined())
    expect(within(list).queryByRole('button', { name: 'Review A1' })).toBeNull()
  })

  test.each([
    ['waiting', { sent: 1, notice: 'waiting' }, 201, 'Saved. The planner is told once it finishes what it is doing.'],
    ['plannerEnded', { sent: 1, notice: 'plannerEnded', message: 'Saved. Its planner has ended: start it again to read them.' }, 202, 'Saved. Its planner has ended: start it again to read them.'],
    ['plannerUnknown (CP7)', { sent: 1, notice: 'plannerUnknown', message: "Saved. Switchboard does not know this plan's planner: connect it from the plan's card." }, 202, "Saved. Switchboard does not know this plan's planner: connect it from the plan's card."],
  ])('a send the planner reads later (%s) says so (APU9)', async (_, body, status, text) => {
    serve(() => [entry(a1())], { reply: () => answer(status, body) })
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))

    expect(await within(view).findByText(text)).toBeDefined()
    const receipt = within(view).getByRole('status', {name:'Decision sent'})
    expect(receipt.querySelector('.motion-safe\\:animate-spin')).toBeNull()
    expect(receipt.textContent).not.toMatch(/reading your decision|review is complete/i)
  })

  test('after Simon\'s own send, the next read listing it as sent leaves his confirmation in place (APU9, APU12)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let sent: string[] = []
    serve(() => [entry(a1(), sent)])
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()

    sent = ['A1']
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(within(view).getByText('Sent. The planner is reading your decision.')).toBeDefined()
    expect(within(view).queryByText('A decision on A1 is already sent.')).toBeNull()
    expect(within(view).queryByText('This plan no longer waits for A1.')).toBeNull()
  })

  test('a refusal is shown next to the buttons as the server words it, and the comment is kept (APU10, APU18)', async () => {
    const refusal = 'A1 is already sent: the planner has not read it yet.'
    serve(() => [entry(a1())], { reply: () => answer(409, { error: refusal }) })
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(dialog('Request changes to the stack review?'), 'Send request'))

    const alert = await within(view).findByRole('alert')
    expect(alert.textContent).toBe(refusal)
    expect(screen.queryByRole('dialog')).toBeNull()
    expect((within(view).getByRole('textbox', { name: 'What should change?' }) as HTMLTextAreaElement).value).toBe('Use Cosmos DB')
    expect(button(view, 'Approve A1').disabled).toBe(false)
  })
})

describe('dialogs, keys and changes underneath (APU11, APU12)', () => {
  test('opening the review moves focus to its heading (APU11)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()

    await waitFor(() => expect(document.activeElement).toBe(within(view).getByRole('heading', { name: 'Plant care — stack review' })))
  })

  test('in a dialog focus starts on its confirming button, Tab stays inside, Escape cancels and focus returns (APU11)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()
    const opener = button(view, 'Approve A1')
    opener.focus()
    fireEvent.click(opener)
    const ask = dialog('Approve the stack review?')
    const approve = button(ask, 'Approve')
    const cancel = button(ask, 'Cancel')

    expect(document.activeElement).toBe(approve)
    // jsdom moves no focus on its own: each landing below is the dialog's doing.
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab' })
    expect(document.activeElement).toBe(cancel)
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab' })
    expect(document.activeElement).toBe(approve)
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab', shiftKey: true })
    expect(document.activeElement).toBe(cancel)
    fireEvent.keyDown(document.activeElement!, { key: 'Tab', code: 'Tab', shiftKey: true })
    expect(document.activeElement).toBe(approve)
    // From outside the dialog, Tab comes back into it.
    approve.blur()
    fireEvent.keyDown(document.body, { key: 'Tab', code: 'Tab' })
    expect(ask.contains(document.activeElement)).toBe(true)
    fireEvent.keyDown(document.activeElement!, { key: 'Escape', code: 'Escape' })

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(opener)
  })

  test('while a dialog is open nothing behind it can be reached (APU11)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()
    expect(view.closest('[inert]')).toBeNull() // Precondition: reachable before.
    fireEvent.click(button(view, 'Approve A1'))
    const ask = dialog('Approve the stack review?')

    expect(view.closest('[inert]')).not.toBeNull()
    expect(ask.closest('[inert]')).toBeNull()
    // The Sessions and Plan tabs, and their shortcut (Ctrl+1 on macOS, Ctrl+Shift+1 on Linux), are behind it too.
    const tabs = screen.getByRole('tablist', { hidden: true })
    expect(tabs.closest('[inert]')).not.toBeNull()
    fireEvent.keyDown(window, { key: '1', code: 'Digit1', ctrlKey: true })
    fireEvent.keyDown(window, { key: '!', code: 'Digit1', ctrlKey: true, shiftKey: true })
    expect(screen.getByRole('tab', { name: /^Plan/, hidden: true }).getAttribute('aria-selected')).toBe('true')
    expect(dialog('Approve the stack review?')).toBeDefined()
    fireEvent.keyDown(document.body, { key: 'Escape', code: 'Escape' })
    expect(view.closest('[inert]')).toBeNull()
    expect(tabs.closest('[inert]')).toBeNull()
  })

  test('the Request changes dialog closes the same way, and focus returns to Send (APU11)', async () => {
    serve(() => [entry(a1())])
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')
    fireEvent.click(button(view, 'Send'))
    const ask = dialog('Request changes to the stack review?')

    expect(document.activeElement).toBe(button(ask, 'Send request'))
    fireEvent.keyDown(document.activeElement!, { key: 'Escape', code: 'Escape' })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(button(view, 'Send'))
  })

  const movedOn = (plan: PlanState) => { plan.waitingFor = null }
  const otherApproval = (plan: PlanState) => { plan.waitingFor = { kind: 'approval', step: 'S6', approval: 'A2', outputs: [] } as unknown as PlanState['waitingFor'] }
  test.each([
    ['the planner moved on, with the Approve dialog open', movedOn, 'dialog'],
    ['it waits for another approval, with the Approve dialog open', otherApproval, 'dialog'],
    ['the planner moved on, with only the review open', movedOn, 'none'],
    ['the planner moved on, with a comment typed', movedOn, 'comment'],
  ] as const)('when %s, nothing is sent, the buttons go, and the view says so (APU12)', async (_, change, open) => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a1()
    const { posted } = serve(() => [entry(current)])
    const view = await openReview()
    if (open === 'dialog') fireEvent.click(button(view, 'Approve A1'))
    if (open === 'comment') requestChanges(view, 'Use Cosmos DB')

    current = a1()
    current.revision = 32
    change(current)
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    await waitFor(() => expect(within(view).getByText('This plan no longer waits for A1.')).toBeDefined())
    expect(screen.queryByRole('dialog')).toBeNull()
    for (const name of ['Approve A1', 'Request changes', 'Send']) expect(within(view).queryByRole('button', { name })).toBeNull()
    expect(within(view).queryByRole('textbox')).toBeNull()
    expect(button(view, 'Back to plans')).toBeDefined()
    if (open === 'comment') {
      const kept = within(view).getByRole('figure', { name: 'Comment not sent' })
      expect(within(kept).getByText('Not sent')).toBeDefined()
      expect(within(kept).getByText('Use Cosmos DB')).toBeDefined()
    } else {
      expect(within(view).queryByRole('figure', { name: 'Comment not sent' })).toBeNull()
    }
    expect(posted).toEqual([])
  })

  test('a read that changes nothing leaves the view as it is: dialog open, comment kept, nothing read again (APU12)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const { posted, reads } = serve(() => [entry(a1())])
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')
    fireEvent.click(button(view, 'Send'))
    expect(dialog('Request changes to the stack review?')).toBeDefined()

    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(dialog('Request changes to the stack review?')).toBeDefined()
    expect(document.activeElement).toBe(button(dialog('Request changes to the stack review?'), 'Send request'))
    expect((within(view).getByRole('textbox', { name: 'What should change?', hidden: true }) as HTMLTextAreaElement).value).toBe('Use Cosmos DB')
    expect(reads).toEqual([ReviewUrl])
    expect(within(view).queryByText(/The planner updated the plan|no longer|already sent/)).toBeNull()
    expect(posted).toEqual([])
  })

  test.each([
    ['leaves the list', () => [] as PlanEntry[], 'This plan is no longer there.'],
    ['cannot be read', () => [{ ...entry(a1()), unreadable: true }], 'This plan cannot be read right now.'],
  ])('when the plan %s while a comment is typed: nothing is sent, the buttons go, the comment stays as not sent (APU12)', async (_, after, sentence) => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let plans: () => PlanEntry[] = () => [entry(a1())]
    const { posted } = serve(() => plans())
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')

    plans = after
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    const shown = await screen.findByRole('region', { name: 'Stack review for A1' })
    await waitFor(() => expect(within(shown).getByText(sentence)).toBeDefined())
    for (const name of ['Approve A1', 'Request changes', 'Send']) expect(within(shown).queryByRole('button', { name })).toBeNull()
    expect(within(within(shown).getByRole('figure', { name: 'Comment not sent' })).getByText('Use Cosmos DB')).toBeDefined()
    expect(button(shown, 'Back to plans')).toBeDefined()
    expect(posted).toEqual([])
  })

  test('a read during Simon\'s own send that lists it as sent is not "from elsewhere": the dialog stays until the answer (APU9, APU12)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let release: () => void = () => {}
    let sent: string[] = []
    serve(() => [entry(a1(), sent)], { reply: () => new Promise((done) => { release = () => done(answer(201, { sent: 1, notice: 'sent' })) }) })
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))

    sent = ['A1'] // The server saved the reply before it answered.
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    expect(dialog('Approve the stack review?')).toBeDefined()
    expect(within(view).queryByText('A decision on A1 is already sent.')).toBeNull()

    await act(async () => release())
    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()
    expect(within(view).queryByText('A decision on A1 is already sent.')).toBeNull()
  })

  test('after Simon\'s own send, the planner moving on keeps his confirmation (APU9, APU12)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let current = a1()
    serve(() => [entry(current)])
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()

    current = a1()
    current.revision = 32
    current.waitingFor = null
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    expect(within(view).getByText(/You approved the tech stack/)).toBeDefined()
    expect(view.textContent).not.toContain('reading your decision')
    expect(within(view).queryByText('This plan no longer waits for A1.')).toBeNull()
    expect(within(view).queryByText(/The planner updated the plan/)).toBeNull()
  })

  test('a decision sent from elsewhere while a dialog is open: it closes, nothing is sent, and the view says so (APU12)', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let sent: string[] = []
    const { posted } = serve(() => [entry(a1(), sent)])
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    expect(dialog('Approve the stack review?')).toBeDefined()

    sent = ['A1'] // Another tab sent it; the plan still waits for A1 until the planner reads it.
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(within(view).getByText('A decision on A1 is already sent.')).toBeDefined()
    expect(within(view).queryByRole('button', { name: 'Approve A1' })).toBeNull()
    expect(button(view, 'Back to plans')).toBeDefined()
    expect(posted).toEqual([])
  })
})

describe('boundaries (APU15–APU18)', () => {
  test('a review at the largest size the schema allows is shown whole: 9 rows, 100 facts, 20 standard changes (APU15)', async () => {
    const review: Review = structuredClone(stackReview)
    review.facts = Array.from({ length: 100 }, (_, n) => ({ ...stackReview.facts[0], layer: stackReview.layers[n % 9].id, fact: `Fact number ${n + 1}` }))
    ;(review as { standardChanges: unknown[] }).standardChanges = Array.from({ length: 20 }, (_, n) => ({ layer: stackReview.layers[n % 9].id, proposal: `Change number ${n + 1}` }))
    serve(() => [entry(a1())], { review: () => answer(200, reviewOf(review)) })
    const view = await openReview()

    expect(within(view).getAllByRole('rowheader')).toHaveLength(9)
    expect(within(view).getAllByText(/^Fact number \d+$/)).toHaveLength(100)
    expect(within(within(view).getByRole('list', { name: 'Changes to the standard' })).getAllByRole('listitem')).toHaveLength(20)
  })

  test('there are no keyboard shortcuts: keys on the page send nothing and open nothing; every action is a button (APU16)', async () => {
    const { posted } = serve(() => [entry(a1())])
    const view = await openReview()
    const heading = within(view).getByRole('heading', { name: 'Plant care — stack review' })
    await waitFor(() => expect(document.activeElement).toBe(heading)) // Precondition: focus is inside the review.

    const keys = [['a', 'KeyA'], ['A', 'KeyA'], ['r', 'KeyR'], ['Enter', 'Enter'], [' ', 'Space'], ['Enter', 'NumpadEnter']]
    const modifiers = [{}, { metaKey: true }, { ctrlKey: true }, { altKey: true }, { shiftKey: true }, { metaKey: true, shiftKey: true }, { ctrlKey: true, shiftKey: true }]
    for (const target of [heading, view, document.body, document]) {
      for (const [key, code] of keys) for (const extra of modifiers) fireEvent.keyDown(target, { key, code, ...extra })
    }
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(within(view).queryByRole('textbox')).toBeNull()
    expect(posted).toEqual([])
    for (const name of ['Approve A1', 'Request changes', 'Back to plans']) expect(button(view, name).tagName).toBe('BUTTON')
  })

  test('a failed send leaves the view as it was, the comment kept, so Simon can try again (APU17)', async () => {
    let fail = true
    const { posted } = serve(() => [entry(a1())], {
      reply: () => (fail ? Promise.reject(new TypeError('offline')) : answer(201, { sent: 1, notice: 'sent' })),
    })
    const view = await openReview()
    requestChanges(view, 'Use Cosmos DB')
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(dialog('Request changes to the stack review?'), 'Send request'))

    const alert = await within(view).findByRole('alert')
    expect(alert.textContent).toMatch(/^Could not reach Switchboard\./)
    expect(alert.textContent).not.toMatch(/answers/)
    expect((within(view).getByRole('textbox', { name: 'What should change?' }) as HTMLTextAreaElement).value).toBe('Use Cosmos DB')
    expect(within(view).getByRole('table', { name: 'Stack review' })).toBeDefined()

    fail = false
    fireEvent.click(button(view, 'Send'))
    fireEvent.click(button(dialog('Request changes to the stack review?'), 'Send request'))
    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()
    expect(posted).toHaveLength(2)
  })

  test('a double click on the confirming button sends once (APU18)', async () => {
    let release: () => void = () => {}
    const { posted } = serve(() => [entry(a1())], { reply: () => new Promise((done) => { release = () => done(answer(201, { sent: 1, notice: 'sent' })) }) })
    const view = await openReview()
    fireEvent.click(button(view, 'Approve A1'))
    const confirm = button(dialog('Approve the stack review?'), 'Approve')

    fireEvent.click(confirm)
    fireEvent.click(confirm)
    await act(async () => release())

    expect(await within(view).findByText('Sent. The planner is reading your decision.')).toBeDefined()
    expect(posted).toHaveLength(1)
  })
})

function labelOf(layer: string): string {
  return stackReview.layers.find((item) => item.id === layer)!.label
}

test('PTC7 PTC8 PTC10 PTC14 PTC15 PTC16 changes receipt is focused, read-only and follows the current state', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  let current = entry(a1())
  const comment = '-- <img src=x> /tmp/review & revise'
  let release = () => {}
  const {posted} = serve(() => [current], {reply: () => new Promise(resolve => {
    release = () => {
      current = entry(a1(), ['A1'])
      resolve(answer(201, {sent: 1, notice: 'sent'}))
    }
  })})
  const view = await openReview()
  requestChanges(view, comment)
  fireEvent.click(button(view, 'Send'))
  const confirm = button(dialog('Request changes to the stack review?'), 'Send request')
  fireEvent.click(confirm)
  expect(confirm.isConnected).toBe(true)
  expect(confirm.disabled).toBe(true)
  fireEvent.click(confirm)
  expect(posted).toHaveLength(1)
  await act(async () => release())
  const result = await within(view).findByRole('status', {name: 'Decision sent'})
  expect(posted).toHaveLength(1)
  expect(document.activeElement).toBe(result)
  expect(result.textContent).toContain('You asked for changes')
  expect(result.textContent).toContain(comment)
  expect(result.querySelector('img')).toBeNull()
  expect(result.textContent).toMatch(/revis.*stack review.*review it again/i)
  expect(within(view).queryByRole('table')).toBeNull()
  fireEvent.click(button(view, 'Show the stack review you asked to change'))
  expect(within(view).getByRole('table')).toBeDefined()
  expect(within(view).queryByRole('button', { name: /Approve A1|Request changes/ })).toBeNull()
  const changed = a1()
  changed.revision++
  current = entry({...changed, waitingFor: Object.assign({}, changed.waitingFor, {approvalRevision: changed.revision - 1})})
  await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
  expect(result.textContent).toContain('reading your decision')
  changed.revision++
  changed.waitingFor = null
  changed.steps.find(step => step.id === 'S5')!.status = 'working'
  current = { ...entry(changed), plannerTerminal:'running' }
  await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
  expect(result.textContent).toContain('You asked for changes')
  expect(result.textContent).not.toContain('reading your decision')
  const revised = a1()
  revised.revision = changed.revision + 1
  current = entry(revised)
  await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
  expect(result.textContent).toContain('The revised review is ready')
  expect(result.textContent).not.toContain('Next: the planner revises')
  current = { ...entry({...changed, revision: revised.revision + 1}), plannerTerminal:'running' }
  await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
  fireEvent.click(button(view, 'Back to plans'))
  const card = await screen.findByRole('article')
  expect(document.activeElement).toBe(card)
  expect(card.textContent).toContain('Planner working')
})

test('PTC9 another tab knows only that a decision was sent', async () => {
  serve(() => [entry(a1(), ['A1'])])
  const list = await showList()
  expect(list.textContent).toContain('Decision sent')
  expect(list.textContent).not.toMatch(/You approved|You asked for changes|Your turn/)
  expect(within(list).queryByRole('button', {name: 'Review A1'})).toBeNull()
})

test('PTC7 PTC8 PTC11 approval shows the actual decision on panel and card, even with an older workflow', async () => {
  let sent: string[] = []
  serve(() => [entry(a1(), sent)], { reply: () => {
    sent = ['A1']
    return answer(201, {sent: 1, notice: 'sent'})
  }})
  const view = await openReview()
  fireEvent.click(button(view, 'Approve A1'))
  fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
  const status = await within(view).findByRole('status', {name: 'Decision sent'})
  expect(document.activeElement).toBe(status)
  expect(status.textContent).toContain('You approved the tech stack')
  expect(status.textContent).toContain('Technology approved. The next step is drafting the PRD.')
  expect(status.querySelector('.motion-safe\\:animate-spin')).toBeTruthy()
  expect(within(view).queryByRole('table')).toBeNull()
  expect(button(view, 'Show the stack review you approved').getAttribute('aria-expanded')).toBe('false')
  fireEvent.click(button(view, 'Back to plans'))
  const card = await screen.findByRole('article')
  expect(card.textContent).toContain('You approved the tech stack')
  expect(card.textContent).not.toMatch(/Simon approves|Your turn/)
  expect(card.textContent).toContain('Technology approved. The next step is drafting the PRD.')
  expect(document.activeElement).toBe(card)
})

test('PTC9 planner exits after notification without changing revision on the receipt and card', async () => {
  const waiting = { ...entry(a1()), plannerTerminal: 'test-planner' }
  serve(() => [waiting])
  const props = {plans:[waiting], failure:null, onChanged:()=>{}}
  const page = render(<PlanList {...props} liveTerminals={['test-planner']} />)
  fireEvent.click(screen.getByRole('button', {name:'Review A1'}))
  fireEvent.click(await screen.findByRole('button', {name:'Approve A1'}))
  fireEvent.click(button(dialog('Approve the stack review?'), 'Approve'))
  const panel = await screen.findByRole('status', {name:'Decision sent'})
  expect(panel.textContent).toContain('reading your decision')
  page.rerender(<PlanList {...props} liveTerminals={[]} />)
  const check = (scope: HTMLElement) => {
    expect(scope.textContent).toContain('You approved the tech stack')
    expect(scope.textContent).toMatch(/planner has ended.*connect/i)
    expect(scope.textContent).not.toMatch(/reading your decision|review is complete/i)
    expect(scope.querySelector('.motion-safe\\:animate-spin')).toBeNull()
  }
  check(panel)
  fireEvent.click(screen.getByRole('button',{name:'Back to plans'}))
  check(screen.getByRole('article'))
})

test('PTC9 successful Send immediately clears the tab action count while GET still shows the old list', async () => {
  serve(() => [entry(a1())])
  const view = await openReview()
  expect(screen.getByRole('tab',{name:'Plan, 1 needs you'})).toBeDefined()
  fireEvent.click(button(view,'Approve A1'))
  fireEvent.click(button(dialog('Approve the stack review?'),'Approve'))
  await screen.findByRole('status',{name:'Decision sent'})
  expect(screen.getByRole('tab',{name:'Plan'})).toBeDefined()
})

describe('S6 PRD1 PRD2 PRD3 PRD4', () => {
  const draft = '# Plants\n\n### PLT-01 Add a plant\n\n**Offline**\n\n<img src=x> ![bad](https://example.com/pixel) [bad](javascript:alert)'
  const prd = { output: waitingForA2.outputs[0], revision: waitingForA2.revision, review: draft }
  const plan = () => structuredClone(waitingForA2) as unknown as PlanState
  async function openPrd(data: unknown = prd) {
    const {posted} = serve(() => [entry(plan())], {review: () => answer(200, data)})
    fireEvent.click(button(await showList(), 'Review A2'))
    const view = await screen.findByRole('region', {name:'PRD for A2'})
    return {view, posted}
  }
  test.each(['', 'PLT-01'])('read a safe PRD, comment on %s and approve the displayed version', async part => {
    const {view, posted} = await openPrd()
    await within(view).findByRole('heading', {name:'Plants'})
    expect(view.querySelector('strong')?.textContent).toBe('Offline')
    expect(view.querySelector('img, a[href^="javascript"]')).toBeNull()
    if (part) fireEvent.change(within(view).getByLabelText('Comment on'), {target:{value:part}})
    fireEvent.change(within(view).getByLabelText('Comment'), {target:{value:'Is this offline?'}})
    fireEvent.click(button(view,'Send comment'))
    await within(view).findByText(/Comment saved/)
    expect(posted[0].body).toEqual({revision:prd.revision,replies:[{kind:'comment',target:'A2',text:'Is this offline?',part:part ? {output:'prd',id:part} : null}]})
    fireEvent.click(button(view,'Approve A2'))
    fireEvent.click(button(dialog('Approve the PRD?'),'Approve'))
    await within(view).findByText('You approved the PRD')
    expect(posted[1].body).toEqual({revision:prd.revision,replies:[{kind:'approve',target:'A2',text:null}]})
    fireEvent.click(button(view,'Show the PRD you approved'))
    expect(within(view).getByRole('heading',{name:'Plants'})).toBeDefined()
    expect(view.textContent).not.toMatch(/tech stack|technology review/i)
  })
  test('request a revised PRD without approving it', async () => {
    const {view,posted} = await openPrd()
    await within(view).findByRole('heading', {name:'Plants'})
    requestChanges(view,'Add offline support')
    fireEvent.click(button(view,'Send'))
    fireEvent.click(button(dialog('Request changes to the PRD?'),'Send request'))
    await within(view).findByText('You asked for changes')
    expect(posted[0].body.replies).toEqual([{kind:'requestChanges',target:'A2',text:'Add offline support'}])
    expect(view.textContent).toContain('revises the PRD')
  })
  test('a different output cannot be approved as a PRD', async () => {
    const {view} = await openPrd(reviewOf())
    await within(view).findByRole('alert')
    expect(within(view).queryByText('Approve A2')).toBeNull()
  })
  test('an unsent PRD comment survives a new A2 round without following it', async () => {
    vi.useFakeTimers({shouldAdvanceTime:true})
    const current = plan()
    const {posted} = serve(() => [entry(current)], {review: () => answer(200, prd)})
    fireEvent.click(button(await showList(),'Review A2'))
    const view = await screen.findByRole('region',{name:'PRD for A2'})
    fireEvent.change(await within(view).findByLabelText('Comment'),{target:{value:'My draft note'}})
    expect(button(view,'Approve A2').disabled).toBe(true)
    current.revision++
    if (current.waitingFor?.kind === 'approval') current.waitingFor.approvalRevision = current.revision
    await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
    expect(within(view).getByText('My draft note')).toBeDefined()
    expect(within(view).queryByText('Send comment')).toBeNull()
    expect(posted).toHaveLength(0)
  })
  test('S6 done stops at A2', async () => {
    const done = plan()
    done.waitingFor = null
    done.steps.find(s => s.id === 'S6')!.status = 'done'
    serve(() => [entry(done)])
    const list = await showList()
    expect(list.textContent).toContain('PRD approved')
    expect(list.querySelector('[aria-current=step]')).toBeNull()
    expect(list.textContent).not.toMatch(/Planner working|Next approval/)
  })
})

describe('S7 architecture decisions', () => {
  const link = 'https://github.com/example/plant-care/pull/42'
  const output = {id:'adrs', kind:'files', step:'S7', title:'Architecture decisions', parts:[{id:'ADR-0001', label:'Storage'}]}
  const review = {index:'[Storage](0001-storage.md)', decisions:[{file:'0001-storage.md', title:'Storage', layer:'data-storage', markdown:'# Storage\n\n**Local** ![bad](https://example.com/pixel)'}]}
  function setup(existing = false, done = false) {
    const plan = structuredClone(waitingForA2) as unknown as PlanState
    plan.repository.isNew = !existing
    plan.steps[5].status = 'done'
    plan.steps[6].status = done ? 'done' : 'waitingForSimon'
    plan.waitingFor = done ? null : {kind:'approval', approval:'A3',step:'S7',outputs:['adrs']}
    const item = {...output,pullRequest:existing ? link : null}
    plan.outputs = [item]
    return {plan, ...serve(() => [entry(plan)], {review:()=>answer(200,{revision:plan.revision,output:item,review})})}
  }
  test.each([true,false])('ADR1 ADR2 ADR3 ADR4 read, comment and use the correct approval path (existing %s)', async existing => {
    const {posted} = setup(existing)
    fireEvent.click(button(await showList(),'Review A3'))
    const view = await screen.findByRole('region',{name:'Architecture decisions for A3'})
    fireEvent.click(await within(view).findByText(/ADR-0001.*Storage/,{selector:'summary'}))
    expect(view.querySelector('details strong')?.textContent).toBe('Local')
    expect(view.querySelector('img')).toBeNull()
    fireEvent.change(within(view).getByLabelText('Comment on'),{target:{value:'ADR-0001'}})
    fireEvent.change(within(view).getByLabelText('Comment'),{target:{value:'Why local?'}})
    fireEvent.click(button(view,'Send comment'))
    await within(view).findByText(/Comment saved/)
    expect(posted[0].body).toMatchObject({replies:[{kind:'comment',target:'A3',part:{output:'adrs',id:'ADR-0001'}}]})
    if (existing) {
      expect(view.querySelector('a[href="'+link+'"]')).toBeTruthy()
      expect(within(view).queryByText('Approve A3')).toBeNull()
      requestChanges(view,'Use cloud storage')
      fireEvent.click(button(view,'Send'))
      fireEvent.click(button(screen.getByRole('dialog'),'Send request'))
      await waitFor(()=>expect(posted[1]?.body).toMatchObject({replies:[{kind:'requestChanges',target:'A3',text:'Use cloud storage'}]}))
    } else {
      fireEvent.click(button(view,'Approve A3'))
      fireEvent.click(button(screen.getByRole('dialog'),'Approve'))
      await waitFor(()=>expect(posted[1]?.body).toMatchObject({replies:[{kind:'approve',target:'A3'}]}))
      fireEvent.click(await within(view).findByRole('button',{name:/Show the architecture decisions/}))
      expect(view.textContent).toContain('Local')
    }
  })
  test('ADR3 revised decisions preserve an unsent comment and disable the stale draft',async()=>{
    vi.useFakeTimers({shouldAdvanceTime:true})
    const {plan,posted} = setup()
    fireEvent.click(button(await showList(),'Review A3'))
    const view = await screen.findByRole('region',{name:'Architecture decisions for A3'})
    fireEvent.change(await within(view).findByLabelText('Comment'),{target:{value:'My decision note'}})
    plan.revision++
    if (plan.waitingFor?.kind === 'approval') plan.waitingFor.approvalRevision = plan.revision
    await act(()=>vi.advanceTimersByTimeAsync(PlanRefreshMs))
    expect(view.textContent).toContain('The architecture decisions have changed')
    expect(view.textContent).toContain('My decision note')
    expect(within(view).queryByText('Approve A3')).toBeNull()
    expect(posted).toHaveLength(0)
  })
  test('ADR5 S7 ends without starting S8',async()=>{
    setup(false,true)
    const list = await showList()
    expect(list.textContent).toContain('Architecture decisions approved')
    expect(list.querySelector('[aria-current=step]')).toBeNull()
  })
})

describe('S8 repository setup', () => {
  const url = 'https://github.com/example/plant-care/pull/42'
  function setup(pullRequest = url) {
    const plan = structuredClone(waitingForA2) as unknown as PlanState
    plan.steps[5].status = plan.steps[6].status = 'done'
    plan.steps[7].status = 'waitingForSimon'
    plan.waitingFor = {kind:'approval',step:'S8',approval:'A4',outputs:['setup']}
    plan.repository.name = 'example/plant-care'
    const output = {id:'setup',step:'S8',kind:'files',pullRequest}
    plan.outputs = [output]
    return plan
  }
  test('RSU1 RSU2 RSU3 RSU4 A4 points to the project PR and explains how to finish',async()=>{
    const {posted}=serve(()=>[entry(setup())])
    const list=await showList()
    const link=within(list).getByRole('link',{name:/review setup PR/i})
    expect(link.getAttribute('href')).toBe(url)
    expect(link.getAttribute('rel')).toContain('noopener')
    expect(within(list).queryByRole("textbox")).toBeNull()
    expect(list.textContent).toMatch(/after merging.*planner/i)
    expect(list.textContent).not.toMatch(/Approve A4|Review A4|Request changes|Send comment|Leave a comment/)
    expect(posted).toEqual([])
  })
  test.each(['http://github.com/example/plant-care/pull/42',url+'?x',url.replace('example','other'),url.replace('42','0'),url+'/files','javascript:alert(1)','stackReview','unreadable','wrong step'])('RSU4 refuses %s',async bad=>{
    const plan=setup(['stackReview','wrong step','unreadable'].includes(bad)?url:bad)
    if(bad==='stackReview') plan.outputs![0].kind='stackReview'
    if(bad==='wrong step') plan.outputs![0].step='S7'
    serve(()=>[{...entry(plan),unreadable:bad==='unreadable'}])
    const list=await showList()
    expect(list.querySelector('a[href*="/pull/"]')).toBeNull()
    expect(list.textContent).not.toMatch(/Approve A4|Review A4|Request changes|Send comment|Leave a comment|Review setup PR/)
  })
  test('RSU5 verified setup stops before S9',async()=>{
    const plan=setup()
    plan.waitingFor=null
    plan.steps[7].status='done'
    serve(()=>[entry(plan)])
    const list=await showList()
    expect(list.textContent).toContain('Repository setup complete')
    expect(list.textContent).not.toMatch(/Next approval|Planner working/)
    expect(list.querySelector('[aria-current=step]')).toBeNull()
  })
})

describe('S9 backlog review',()=>{
  function waiting() {
    const plan=structuredClone(waitingForA2) as unknown as PlanState
    for(const step of plan.steps.slice(5,8)) step.status='done'
    plan.steps[8].status='waitingForSimon'
    plan.waitingFor={kind:'approval',step:'S9',approval:'A5',outputs:['backlog'],approvalRevision:plan.revision}
    plan.outputs=[{...plan.outputs![0],id:'backlog',step:'S9',kind:'backlog',title:'Backlog'}]
    return plan
  }
  async function openBacklog(kind='backlog') {
    const plan=waiting()
    const {posted,reads}=serve(()=>[entry(plan)],{review:()=>answer(200,{revision:plan.revision,output:{...waitingForA2.outputs[0],id:'backlog',kind},review:'## PLT-01 Add a plant\n\n**Outcome**\n\n<img src=x>'})})
    fireEvent.click(button(await showList(),'Review A5'))
    return {view:await screen.findByRole('region',{name:'Backlog for A5'}),posted,reads}
  }
  test.each(['','PLT-01'])('BKL2 BKL3 BKL4 comment on %s and approve the displayed backlog',async part=>{
    const {view,posted,reads}=await openBacklog()
    await within(view).findByRole('heading',{name:'PLT-01 Add a plant'})
    expect(view.querySelector('img')).toBeNull()
    if(part) fireEvent.change(within(view).getByLabelText('Comment on'),{target:{value:part}})
    fireEvent.change(within(view).getByLabelText('Comment'),{target:{value:'Keep this small'}})
    expect(button(view,'Approve A5').disabled).toBe(true)
    fireEvent.click(button(view,'Send comment'))
    await within(view).findByText(/Comment saved/)
    expect(posted[0].body.replies).toEqual([{kind:'comment',target:'A5',text:'Keep this small',part:part?{output:'backlog',id:part}:null}])
    fireEvent.click(button(view,'Approve A5'))
    fireEvent.click(button(dialog('Approve the backlog?'),'Approve'))
    await within(view).findByText('You approved the backlog')
    expect(posted[1].body.replies).toEqual([{kind:'approve',target:'A5',text:null}])
    fireEvent.click(button(view,'Show the backlog you approved'))
    expect(reads).toHaveLength(1)
    expect(within(view).getByRole('heading',{name:'PLT-01 Add a plant'})).toBeDefined()
    expect(view.textContent).not.toMatch(/technology|PRD|architecture decisions/i)
  })
  test('BKL4 approving a single issue leaves A5 open',async()=>{
    const {view,posted}=await openBacklog()
    fireEvent.change(await within(view).findByLabelText('Comment on'),{target:{value:'PLT-01'}})
    fireEvent.click(button(view,'Approve issue'))
    await within(view).findByText(/Issue approval saved/)
    expect(posted[0].body.replies).toEqual([{kind:'comment',target:'A5',part:{output:'backlog',id:'PLT-01'},text:'Approved issue PLT-01.'}])
    expect(button(view,'Approve A5')).toBeDefined()
  })
  test.each([['Remove issue','Remove PLT-01'],['Send issue back','Revise PLT-01'],['Remove backlog','Remove the entire backlog']])('BKL4 %s returns the draft for revision',async(action,reason)=>{
    const {view,posted}=await openBacklog()
    const select=await within(view).findByLabelText('Comment on')
    if(action!=='Remove backlog') fireEvent.change(select,{target:{value:'PLT-01'}})
    fireEvent.click(button(view,action))
    fireEvent.click(button(view,'Send'))
    fireEvent.click(button(dialog('Request changes to the backlog?'),'Send request'))
    await within(view).findByText('You asked for changes')
    expect(posted[0].body.replies[0].text).toContain(reason)
    expect(posted[0].body.replies[0].kind).toBe('requestChanges')
  })
  test('BKL4 ask for a revised backlog',async()=>{
    const {view,posted}=await openBacklog()
    await within(view).findByText('Approve A5')
    requestChanges(view,'Split the first issue')
    fireEvent.click(button(view,'Send'))
    fireEvent.click(button(dialog('Request changes to the backlog?'),'Send request'))
    await within(view).findByText('You asked for changes')
    expect(posted[0].body.replies).toEqual([{kind:'requestChanges',target:'A5',text:'Split the first issue'}])
  })
  test('BKL4 never offers A5 for a stack review',async()=>{
    const plan=waiting()
    plan.outputs![0].kind='stackReview'
    serve(()=>[entry(plan)])
    expect(within(await showList()).queryByText('Review A5')).toBeNull()
  })
  test('BKL4 rejects a different output kind',async()=>{
    const {view}=await openBacklog('document')
    await within(view).findByRole('alert')
    expect(within(view).queryByText('Approve A5')).toBeNull()
  })
  test('BKL5 completion stops before publication',async()=>{
    const plan=waiting()
    plan.waitingFor=null
    plan.steps[8].status='done'
    serve(()=>[entry(plan)])
    const list=await showList()
    expect(list.textContent).toContain('Backlog approved')
    expect(list.textContent).not.toMatch(/Open in Factory|Review A5/)
  })
})
