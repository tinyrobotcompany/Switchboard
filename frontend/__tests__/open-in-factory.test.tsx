import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect, useRef } from 'react'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import { FactoryBoard } from '../app/_factory/FactoryBoard'
import { summarise } from '../app/_plan/progress'
import type { PlanEntry, PlanState, StepStatus } from '../app/_plan/api'
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'

// OIF1 to OIF10: Open in Factory on a plan card (docs/rules/OIF-open-in-factory.md). The fixture's plan is in S11 with
// S10 done, in the repository example/switchboard, at /Users/example/demo-project.

const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
type Reply = ReturnType<typeof answer> | Promise<ReturnType<typeof answer>>

const Repo = 'example/switchboard'

/** A plan as an agent may write it: its repository name is not checked yet. */
type Plan = Omit<PlanState, "repository"> & { repository: { path: string | null; name: unknown; isNew: boolean } }
const plan = (change: (p: Plan) => void = () => {}): PlanState => {
  const p = structuredClone(building) as unknown as Plan
  change(p)
  return p as unknown as PlanState
}
const entry = (state: PlanState = plan(), over: Partial<PlanEntry> = {}): PlanEntry => ({ plan: state, workflow: null, plannerTerminal: null, ...over })
const withS10 = (status: StepStatus) => plan((p) => { p.steps.find((s) => s.id === 'S10')!.status = status })

const board = (repository = Repo, over: Record<string, unknown> = {}) => ({
  repository,
  readAt: '2026-12-25T09:00:00Z',
  truncated: false,
  counts: { ready: 1, inProgress: 0, needsDecision: 0, blocked: 0, notReady: 0 },
  items: [{ number: 3, title: 'First issue', priority: null, status: 'ready', reason: 'Ready for an agent', parent: null }],
  runs: [],
  canStart: true,
  ...over,
})

/** Switchboard answering the page: the plans, the known repositories, and each board read and start in turn. */
function serve({ plans = { plans: [entry()], starting: [], archived: [] } as unknown, boards = [] as Reply[], starts = [] as Reply[],
  known = [{ repository: 'tinyrobotcompany/Switchboard', uses: 'plan coding-factory' }] } = {}) {
  let read = 0
  let start = 0
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/plans' && (init?.method ?? 'GET') === 'GET') return answer(200, plans)
    if (url === '/api/factory/repositories') return answer(200, { repositories: known })
    if (url === '/api/factory/board' && init?.method === 'POST') {
      const asked = JSON.parse(String(init.body)).repo
      return read < boards.length ? boards[read++] : answer(200, board(asked))
    }
    if (url === '/api/factory/runs' && init?.method === 'POST') return start < starts.length ? starts[start++] : answer(201, { terminal: 'x' })
    if (url === '/api/terminals') return answer(200, [])
    return answer(404, {})
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const posts = (fetchMock: ReturnType<typeof serve>) =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method !== undefined && (init as RequestInit).method !== 'GET')
    .map(([url, init]) => ({ url, body: JSON.parse(String((init as RequestInit).body)) }))
const boardReads = (fetchMock: ReturnType<typeof serve>) =>
  posts(fetchMock).filter((post) => post.url === '/api/factory/board').map((post) => post.body.repo)

function pending() {
  let release: (value: ReturnType<typeof answer>) => void = () => {}
  const reply = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
  return { reply, release: (value: ReturnType<typeof answer>) => act(async () => release(value)) }
}

function Overview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p>Session overview</p>
}

/** An overview whose sign-in can be lost and won back (FB33). */
function Flaky({ view }: { view: SessionsView }) {
  const signed = useRef(false) // Signs in once, on mount: a tab change never signs in again.
  useEffect(() => {
    if (signed.current) return
    signed.current = true
    view.onSignedIn('signed-in')
  }, [view])
  return <>
    <button type="button" onClick={() => view.onSignedIn('failed')}>Lose sign-in</button>
    <button type="button" onClick={() => view.onSignedIn('signed-in')}>Sign in again</button>
  </>
}

const tab = (name: RegExp) => screen.getByRole('tab', { name })
const selected = (name: RegExp) => tab(name).getAttribute('aria-selected') === 'true'

async function planTab() {
  render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
  fireEvent.click(tab(/^Plan/))
  return within(await screen.findByRole('list', { name: 'Plans' })).getAllByRole('article')[0]
}
const openButton = (card: HTMLElement) => within(card).queryByRole('button', { name: 'Open in Factory' })
const boardHeading = (repository: string) => screen.findByRole('heading', { name: `Issues in ${repository}` })

describe('the repository name a plan offers the factory (OIF1)', () => {
  test.each([
    ['owner/name', 'example/switchboard', 'example/switchboard'],
    ['dots, underscores and dashes', 'tiny-robot/my_repo.web', 'tiny-robot/my_repo.web'],
    ['null', null, null],
    ['empty', '', null],
    ['a number', 42, null],
    ['no slash', 'switchboard', null],
    ['a third segment', 'example/switchboard/extra', null],
    ['a folder path', '/Users/example/demo-project', null],
    ['a space', 'example/switch board', null],
    ['a control character', 'example/switch\u0007board', null],
    ['a dot-dot name', 'example/..', null],
    ['a leading dash', '-example/switchboard', null],
    ['a dot name', 'example/.', null],
    ['an underscore in the owner', 'tiny_robot/x', null],
    ['a dot in the owner', 'tiny.robot/x', null],
    ['an owner of 40 characters', `${'a'.repeat(40)}/x`, null],
    ['an owner of 39 characters', `${'a'.repeat(39)}/x`, `${'a'.repeat(39)}/x`],
    ['a name of 101 characters', `x/${'a'.repeat(101)}`, null],
    ['a name of 100 characters', `x/${'a'.repeat(100)}`, `x/${'a'.repeat(100)}`],
  ])('OIF1: %s', (_, name, expected) => {
    const summary = summarise(entry(plan((p) => { p.repository.name = name })))
    expect(summary.repository.name).toBe(expected)
  })

  test('OIF1: the label, which may be the folder path, is never taken for the name', () => {
    const summary = summarise(entry(plan((p) => { p.repository.name = null })))
    expect(summary.repository.label).toBe('/Users/example/demo-project') // Precondition: the label is the path.
    expect(summary.repository.name).toBeNull()
  })
})

describe('when a plan card offers Open in Factory (OIF2)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('OIF2: offered once S10 is done, in a later step', async () => {
    serve()
    const card = await planTab()
    expect(within(card).getByText('S11')).toBeTruthy() // Precondition: the plan is in S11.
    expect(openButton(card)).not.toBeNull()
  })

  test('OIF2: still offered once every step is done', async () => {
    serve({ plans: { plans: [entry(plan((p) => { p.steps.forEach((s) => { s.status = 'done' }) }))], starting: [], archived: [] } })
    const card = await planTab()
    expect(within(card).getByText('All steps done')).toBeTruthy()
    expect(openButton(card)).not.toBeNull()
  })

  test.each<[string, StepStatus]>([
    ['not started', 'notStarted'],
    ['in progress', 'working'],
    ['waiting for Simon', 'waitingForSimon'],
    ['not applicable', 'notApplicable'],
  ])('OIF2: not offered while S10 is %s', async (_, status) => {
    serve({ plans: { plans: [entry(withS10(status))], starting: [], archived: [] } })
    const card = await planTab()
    expect(within(card).getByText(Repo)).toBeTruthy() // Precondition: the plan has a repository name.
    expect(openButton(card)).toBeNull()
  })

  test('OIF2: not offered when the plan has no S10', async () => {
    serve({ plans: { plans: [entry(plan((p) => { p.steps = p.steps.filter((s) => s.id !== 'S10') }))], starting: [], archived: [] } })
    expect(openButton(await planTab())).toBeNull()
  })

  test('OIF2: not offered without a repository name', async () => {
    serve({ plans: { plans: [entry(plan((p) => { p.repository.name = null }))], starting: [], archived: [] } })
    const card = await planTab()
    expect(within(card).getByText('/Users/example/demo-project')).toBeTruthy() // Precondition: the card shows the path.
    expect(openButton(card)).toBeNull()
  })

  test('OIF2: not offered on a card whose plan cannot be read now, whatever its last good state', async () => {
    serve({ plans: { plans: [entry(plan(), { unreadable: true })], starting: [], archived: [] } })
    const card = await planTab()
    expect(within(card).getByText("This plan's file could not be read")).toBeTruthy()
    expect(openButton(card)).toBeNull()
  })

  test('OIF2: not offered on a starting plan or an archived plan', async () => {
    serve({ plans: {
      plans: [],
      starting: [{ id: 'new-plan', idea: 'A starting plan', terminal: '0d9e8f7a-6b5c-4d3e-8f2a-1b0c9d8e7f6a', startedAt: new Date().toISOString(),
        agent: 'claudeCode', repository: { path: '/Users/example/demo-project', name: Repo, isNew: false } }],
      archived: [{ id: 'old-plan', idea: 'An archived plan' }],
    } })
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(tab(/^Plan/))
    await screen.findByText('A starting plan')
    fireEvent.click(screen.getByRole('button', { name: 'Archived (1)' }))
    await screen.findByText('An archived plan')
    expect(screen.queryByRole('button', { name: 'Open in Factory' })).toBeNull()
  })
})

describe('pressing Open in Factory (OIF3 to OIF10)', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('OIF3: shows the Factory tab with the plan repository read, remembered, and read again by Refresh', async () => {
    const fetchMock = serve()
    fireEvent.click(openButton(await planTab())!)

    await waitFor(() => expect(selected(/^Factory/)).toBe(true))
    expect(selected(/^Plan/)).toBe(false)
    await boardHeading(Repo)
    expect(await screen.findByText('First issue')).toBeTruthy()
    expect(boardReads(fetchMock)).toEqual([Repo])
    expect(localStorage.getItem('switchboard.factory.repository')).toBe(Repo)

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    await waitFor(() => expect(boardReads(fetchMock)).toEqual([Repo, Repo]))
  })

  test('OIF3: a known repository shows as chosen; one not known is read all the same', async () => {
    serve({ known: [{ repository: Repo, uses: 'plan switchboard-build' }, { repository: 'tinyrobotcompany/Switchboard', uses: 'plan x' }] })
    fireEvent.click(openButton(await planTab())!)
    await screen.findByText('First issue')
    expect(screen.getByRole('button', { name: new RegExp(`^${Repo}`) }).getAttribute('aria-pressed')).toBe('true')
    expect(screen.getByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }).getAttribute('aria-pressed')).toBe('false')
  })

  test('OIF4: a refusal shows as the board failure, never as the Other repository field refusal, and the field keeps its text', async () => {
    serve({ boards: [answer(400, { message: 'Name the repository as owner/name' })], known: [] })
    const card = await planTab()
    fireEvent.click(tab(/^Factory/))
    const field = await screen.findByRole('textbox') as HTMLInputElement // FB28: no known repository opens the field.
    fireEvent.change(field, { target: { value: 'half/typed' } })
    fireEvent.click(tab(/^Plan/))
    fireEvent.click(openButton(card)!)

    const message = await screen.findByText('Name the repository as owner/name')
    expect(message.closest('section')?.getAttribute('aria-labelledby')).toBe('factory-board') // The board's failure.
    expect(screen.getByRole('button', { name: 'Try again' })).toBeTruthy()
    expect(field.value).toBe('half/typed')
    expect(field.getAttribute('aria-invalid')).not.toBe('true')
  })

  test('OIF4: without a known folder the board says it cannot start an Agent in Chief there', async () => {
    serve({ boards: [answer(200, board(Repo, { canStart: false }))] })
    fireEvent.click(openButton(await planTab())!)
    expect(await screen.findByText(`Switchboard knows no folder of ${Repo}, so it cannot start an Agent in Chief here.`)).toBeTruthy()
  })

  test('OIF5: focus moves to the board heading, which is outside the tab order', async () => {
    serve()
    fireEvent.click(openButton(await planTab())!)
    const heading = await boardHeading(Repo)
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(heading.getAttribute('tabindex')).toBe('-1')
  })

  test.each([
    ['a read', 'read'],
    ['a start', 'start'],
  ])('OIF6: unavailable during %s: it keeps focus, does nothing, says why, and is available again once it ends', async (_, kind) => {
    const slow = pending()
    const fetchMock = serve(kind === 'read'
      ? { boards: [answer(200, board('tinyrobotcompany/Switchboard')), slow.reply] }
      : { starts: [slow.reply] })
    render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
    fireEvent.click(tab(/^Factory/))
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    await screen.findByText('First issue')
    if (kind === 'read') {
      fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
      await screen.findByText('Reading issues from GitHub…')
    } else {
      fireEvent.click(screen.getByRole('button', { name: 'Start Agent in Chief' }))
      fireEvent.click(await screen.findByRole('button', { name: 'Start' }))
      await screen.findByRole('button', { name: 'Starting…' })
    }
    const before = boardReads(fetchMock)

    fireEvent.click(tab(/^Plan/))
    const button = openButton(within(await screen.findByRole('list', { name: 'Plans' })).getAllByRole('article')[0])!
    expect(button.getAttribute('aria-disabled')).toBe('true')
    expect(screen.getByText('The factory board is busy. Try again when it finishes.').id).toBe(button.getAttribute('aria-describedby'))
    button.focus()
    fireEvent.click(button)
    expect(selected(/^Plan/)).toBe(true) // No tab change.
    expect(document.activeElement).toBe(button)
    expect(boardReads(fetchMock)).toEqual(before) // No read.

    await (kind === 'read'
      ? slow.release(answer(200, board('tinyrobotcompany/Switchboard')))
      : slow.release(answer(201, { terminal: '0d9e8f7a-6b5c-4d3e-8f2a-1b0c9d8e7f6a' })))
    await waitFor(() => expect(button.getAttribute('aria-disabled')).not.toBe('true'))
    expect(button.hasAttribute('aria-describedby')).toBe(false)
    if (kind === 'start') {
      fireEvent.click(tab(/^Factory/))
      expect(await screen.findByText('Agent in Chief running')).toBeTruthy() // FR15: the start's outcome is on its board.
    }
  })

  test('OIF6: two presses at once run one read', async () => {
    const slow = pending()
    const fetchMock = serve({ boards: [slow.reply] })
    const card = await planTab()
    fireEvent.click(openButton(card)!)
    fireEvent.click(tab(/^Plan/))
    fireEvent.click(openButton(card)!)
    expect(boardReads(fetchMock)).toEqual([Repo])
    await slow.release(answer(200, board()))
  })

  test('OIF7: pressed before Factory was ever shown, only the plan repository is read, never the remembered one', async () => {
    localStorage.setItem('switchboard.factory.repository', 'tinyrobotcompany/Switchboard')
    const fetchMock = serve()
    fireEvent.click(openButton(await planTab())!)
    await screen.findByText('First issue')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(boardReads(fetchMock)).toEqual([Repo])
  })

  test('OIF8: pressing it again for the same repository reads the board again', async () => {
    const fetchMock = serve()
    const card = await planTab()
    fireEvent.click(openButton(card)!)
    await screen.findByText('First issue')
    fireEvent.click(tab(/^Plan/))
    fireEvent.click(openButton(card)!)
    await waitFor(() => expect(boardReads(fetchMock)).toEqual([Repo, Repo]))
  })

  test('OIF9: it sends nothing but the board read', async () => {
    const fetchMock = serve()
    fireEvent.click(openButton(await planTab())!)
    await screen.findByText('First issue')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(posts(fetchMock)).toEqual([{ url: '/api/factory/board', body: { repo: Repo } }])
  })

  test('OIF10: a native button, named Open in Factory, styled as a secondary button', async () => {
    serve()
    const button = openButton(await planTab())!
    expect(button.tagName).toBe('BUTTON')
    expect(button.getAttribute('type')).toBe('button')
    expect(button.hasAttribute('data-main-action')).toBe(false)
    expect(button.className).not.toMatch(/bg-accent/)
    expect(button.className).toContain('border-line')
  })

  test('OIF11: a board that starts afresh never reads an earlier press', async () => {
    const fetchMock = serve()
    render(<PlanTabs sessions={(view) => <Flaky view={view} />} />)
    fireEvent.click(tab(/^Plan/))
    fireEvent.click(openButton(within(await screen.findByRole('list', { name: 'Plans' })).getAllByRole('article')[0])!)
    await screen.findByText('First issue')
    expect(boardReads(fetchMock)).toEqual([Repo]) // Precondition: the press was read once.

    fireEvent.click(tab(/^Sessions/))
    localStorage.removeItem('switchboard.factory.repository')
    fireEvent.click(screen.getByRole('button', { name: 'Lose sign-in' }))
    fireEvent.click(screen.getByRole('button', { name: 'Sign in again' }))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(boardReads(fetchMock)).toEqual([Repo])
    // FB2: the fresh board reads the repository remembered from last time on its first show, and only that one.
    localStorage.setItem('switchboard.factory.repository', 'tinyrobotcompany/Switchboard')
    fireEvent.click(tab(/^Factory/))
    await waitFor(() => expect(boardReads(fetchMock)).toEqual([Repo, 'tinyrobotcompany/Switchboard']))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(boardReads(fetchMock)).toEqual([Repo, 'tinyrobotcompany/Switchboard'])
  })

  test('OIF6: a request that reaches a busy board is dropped whole: no read, and no focus move later', async () => {
    const slow = pending()
    const fetchMock = serve({ starts: [slow.reply] })
    const { rerender } = render(<FactoryBoard signedIn shown request={null} />)
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Start Agent in Chief' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Start' }))
    await screen.findByRole('button', { name: 'Starting…' })

    const starting = screen.getByRole('button', { name: 'Starting…' })
    expect(document.activeElement).toBe(starting) // Precondition: FR14 keeps focus on the start.
    rerender(<FactoryBoard signedIn shown request={{ repository: 'tinyrobotcompany/Switchboard', seq: 1 }} />)
    await act(async () => {})
    expect(document.activeElement).toBe(starting) // Dropped: focus does not move to the heading.
    await slow.release(answer(201, { terminal: '0d9e8f7a-6b5c-4d3e-8f2a-1b0c9d8e7f6a' }))
    const open = await screen.findByRole('button', { name: 'Open in Sessions' })
    expect(document.activeElement).toBe(open) // FR15 keeps its focus.
    expect(boardReads(fetchMock)).toEqual(['tinyrobotcompany/Switchboard'])

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    await waitFor(() => expect(boardReads(fetchMock)).toEqual(['tinyrobotcompany/Switchboard', 'tinyrobotcompany/Switchboard']))
    await screen.findByText('First issue')
    expect(document.activeElement).not.toBe(screen.getByRole('heading', { name: 'Issues in tinyrobotcompany/Switchboard' }))
  })

  test('OIF12: losing sign-in during a read leaves Open in Factory available, without the busy note', async () => {
    const slow = pending()
    serve({ boards: [slow.reply] })
    render(<PlanTabs sessions={(view) => <Flaky view={view} />} />)
    fireEvent.click(tab(/^Plan/))
    const card = within(await screen.findByRole('list', { name: 'Plans' })).getAllByRole('article')[0]
    fireEvent.click(openButton(card)!)
    fireEvent.click(tab(/^Plan/))
    expect(openButton(card)!.getAttribute('aria-disabled')).toBe('true') // Precondition: the board is busy.

    fireEvent.click(tab(/^Sessions/))
    fireEvent.click(screen.getByRole('button', { name: 'Lose sign-in' }))
    fireEvent.click(tab(/^Plan/))
    expect(openButton(card)!.getAttribute('aria-disabled')).not.toBe('true')
    expect(screen.queryByText('The factory board is busy. Try again when it finishes.')).toBeNull()
    await slow.release(answer(200, board()))
  })

  test('OIF12: a press while not signed in reads nothing, then or once sign-in comes back', async () => {
    const fetchMock = serve()
    render(<PlanTabs sessions={(view) => <Flaky view={view} />} />)
    fireEvent.click(tab(/^Plan/))
    const card = within(await screen.findByRole('list', { name: 'Plans' })).getAllByRole('article')[0]
    fireEvent.click(tab(/^Sessions/))
    fireEvent.click(screen.getByRole('button', { name: 'Lose sign-in' }))
    fireEvent.click(tab(/^Plan/))
    fireEvent.click(openButton(card)!)
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(boardReads(fetchMock)).toEqual([])

    fireEvent.click(tab(/^Sessions/))
    fireEvent.click(screen.getByRole('button', { name: 'Sign in again' }))
    fireEvent.click(tab(/^Plan/))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(boardReads(fetchMock)).toEqual([])
  })
})
