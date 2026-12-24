import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import { FactoryBoard } from '../app/_factory/FactoryBoard'

// FR12 to FR15: starting an Agent in Chief from the Factory board (docs/rules/FR-factory-run.md). The server decides
// whether a start may happen and says why not; the page asks first, runs one start at a time and shows the answer.

const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
type Reply = ReturnType<typeof answer> | Promise<ReturnType<typeof answer>>

const Running = '6f1c2b3a-4d5e-4f60-8a7b-9c0d1e2f3a4b'
const Started = '0d9e8f7a-6b5c-4d3e-8f2a-1b0c9d8e7f6a'

const board = (over: Partial<Record<string, unknown>> = {}) => ({
  repository: 'tinyrobotcompany/Switchboard',
  readAt: '2026-12-24T09:00:00Z',
  truncated: false,
  counts: { ready: 2, inProgress: 1, needsDecision: 1, blocked: 1, notReady: 1 },
  items: [
    { number: 12, title: 'Ready one', priority: 'P0', status: 'ready', reason: 'Ready for an agent', parent: null },
    { number: 14, title: 'Ready two', priority: null, status: 'ready', reason: 'Ready for an agent', parent: null },
    { number: 13, title: 'Taken', priority: null, status: 'inProgress', reason: 'PR #230 is a draft', parent: null },
    { number: 20, title: 'Choose', priority: null, status: 'needsDecision', reason: 'A decision for you', parent: null },
    { number: 21, title: 'Waits', priority: null, status: 'blocked', reason: 'Blocked by #168', parent: null },
    { number: 22, title: 'Vague', priority: null, status: 'notReady', reason: 'No acceptance criteria', parent: null },
  ],
  runs: [],
  canStart: true,
  ...over,
})

const listed = (ids: string[]) => answer(200, ids.map((id) => ({ id, agent: 'claudeCode', projectDirectory: '/p', startedAt: '2026-12-24T09:00:00Z' })))

/** Switchboard answering the page: `boards` and `starts` answer each board read and each start in turn. */
function serve({ boards = [answer(200, board())] as Reply[], starts = [answer(201, { terminal: Started })] as Reply[], terminals = [listed([Started, Running])] as Reply[] } = {}) {
  let read = 0
  let start = 0
  let list = 0
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/factory/repositories') return answer(200, { repositories: [{ repository: 'tinyrobotcompany/Switchboard', uses: 'plan coding-factory' }, { repository: 'simonholmes001/voxa', uses: 'plan voxa' }] })
    if (url === '/api/factory/board' && init?.method === 'POST') return boards[Math.min(read++, boards.length - 1)]
    if (url === '/api/factory/runs' && init?.method === 'POST') return starts[Math.min(start++, starts.length - 1)]
    if (url === '/api/terminals') return terminals[Math.min(list++, terminals.length - 1)]
    if (url === '/api/plans') return answer(200, { plans: [] })
    return answer(404, {})
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const posted = (fetchMock: ReturnType<typeof serve>, path: string) =>
  fetchMock.mock.calls.filter(([url, init]) => url === path && (init as RequestInit | undefined)?.method === 'POST')
    .map(([, init]) => JSON.parse((init as RequestInit).body as string))

function pending() {
  let release: (value: ReturnType<typeof answer>) => void = () => {}
  const reply = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
  return { reply, release: (value: ReturnType<typeof answer>) => act(async () => release(value)) }
}

async function showBoard(onOpenRun = vi.fn()) {
  render(<FactoryBoard signedIn shown onOpenRun={onOpenRun} />)
  fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
  await screen.findByRole('heading', { name: /^Ready/ })
  return onOpenRun
}

const card = (number: number) => screen.getByText(`#${number}`).closest('article') as HTMLElement
const startButton = (number: number) => within(card(number)).getByRole('button', { name: 'Start Agent in Chief' })

async function ask(number: number) {
  fireEvent.click(startButton(number))
  return within(card(number)).findByRole('button', { name: 'Start' })
}

describe('starting an Agent in Chief from the board', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('only a Ready issue offers Start Agent in Chief', async () => { // FR12
    serve()
    await showBoard()

    expect(within(card(12)).getByRole('button', { name: 'Start Agent in Chief' })).toBeTruthy()
    expect(within(card(14)).getByRole('button', { name: 'Start Agent in Chief' })).toBeTruthy()
    for (const number of [13, 20, 21, 22]) expect(within(card(number)).queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    expect(screen.queryByText(/cannot start an Agent in Chief here/)).toBeNull()
  })

  test('a board with no folder offers no start and says why, once', async () => { // FR12
    serve({ boards: [answer(200, board({ canStart: false }))] })
    await showBoard()

    expect(screen.queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    expect(screen.getAllByText('Switchboard knows no folder of tinyrobotcompany/Switchboard, so it cannot start an Agent in Chief here.')).toHaveLength(1)
  })

  test('a board with no open issues and no folder still says why it cannot start one', async () => { // FR12
    serve({ boards: [answer(200, board({ canStart: false, items: [], counts: { ready: 0, inProgress: 0, needsDecision: 0, blocked: 0, notReady: 0 } }))] })
    render(<FactoryBoard signedIn shown onOpenRun={vi.fn()} />)
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText('tinyrobotcompany/Switchboard has no open issues')).toBeTruthy()
    expect(screen.getAllByText('Switchboard knows no folder of tinyrobotcompany/Switchboard, so it cannot start an Agent in Chief here.')).toHaveLength(1)
  })

  test('an issue with a going run shows it running, on any card, instead of Start', async () => { // FR12 FR15
    serve({ boards: [answer(200, board({ runs: [{ issue: 12, terminal: Running }, { issue: 13, terminal: Started }] }))] })
    await showBoard()

    for (const number of [12, 13]) {
      expect(within(card(number)).getByText('Agent in Chief running')).toBeTruthy()
      expect(within(card(number)).getByRole('button', { name: 'Open in Sessions' })).toBeTruthy()
    }
    expect(within(card(12)).queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    expect(startButton(14)).toBeTruthy()
  })

  test('pressing it asks first, on the card, with focus on Start; nothing is sent yet', async () => { // FR13
    const fetchMock = serve()
    await showBoard()

    const start = await ask(12)

    expect(within(card(12)).getByText('Start an Agent in Chief for #12? It will ask you about the issue before it plans.')).toBeTruthy()
    expect(within(card(12)).getByRole('button', { name: 'Cancel' })).toBeTruthy()
    expect(document.activeElement).toBe(start)
    expect(posted(fetchMock, '/api/factory/runs')).toEqual([])
  })

  const closers: { name: string; close: () => void }[] = [
    { name: 'Cancel', close: () => fireEvent.click(within(card(12)).getByRole('button', { name: 'Cancel' })) },
    { name: 'Escape', close: () => fireEvent.keyDown(document.activeElement as HTMLElement, { key: 'Escape' }) },
  ]
  test.each(closers)('$name closes the question and puts focus back on Start Agent in Chief', async ({ close }) => { // FR13
    const fetchMock = serve()
    await showBoard()
    await ask(12)

    close()

    expect(within(card(12)).queryByText(/^Start an Agent in Chief for #12\?/)).toBeNull()
    expect(document.activeElement).toBe(startButton(12))
    expect(posted(fetchMock, '/api/factory/runs')).toEqual([])
  })

  test('only one question is open at a time', async () => { // FR13
    serve()
    await showBoard()
    await ask(12)

    const second = await ask(14)

    expect(within(card(12)).queryByText(/^Start an Agent in Chief/)).toBeNull()
    expect(screen.getAllByRole('button', { name: 'Start' })).toEqual([second])
  })

  test('Start sends one start for that issue; while it runs, every start is unavailable and nothing else is read', async () => { // FR14 FR1
    const slow = pending()
    const fetchMock = serve({ starts: [slow.reply] })
    await showBoard()
    const start = await ask(12)
    start.focus()

    fireEvent.click(start)

    expect(await within(card(12)).findByText('Starting…')).toBeTruthy()
    const starting = within(card(12)).getByRole('button', { name: 'Starting…' })
    expect(starting.getAttribute('aria-disabled')).toBe('true')
    expect((starting as HTMLButtonElement).disabled).toBe(false) // a browser moves focus off a disabled button (FB32)
    expect(document.activeElement).toBe(starting)
    expect(startButton(14).getAttribute('aria-disabled')).toBe('true')
    fireEvent.click(starting)
    fireEvent.click(startButton(14))
    expect(within(card(14)).queryByText(/^Start an Agent in Chief/)).toBeNull()
    await slow.release(answer(201, { terminal: Started }))

    expect(posted(fetchMock, '/api/factory/runs')).toEqual([{ repo: 'tinyrobotcompany/Switchboard', issue: 12 }])
  })

  // FR14: one case per control that starts a board read. While a start runs, each says it is unavailable and reads
  // nothing, so the start's answer always lands on the board it was made from.
  const readers: { name: string; press: () => void }[] = [
    { name: 'Refresh', press: () => fireEvent.click(screen.getByRole('button', { name: 'Refresh' })) },
    { name: 'a repository button', press: () => fireEvent.click(screen.getByRole('button', { name: /^simonholmes001\/voxa/ })) },
    { name: 'Show issues', press: () => {
      fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'simonholmes001/voxa' } })
      fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))
    } },
    { name: 'Enter in the field', press: () => {
      const field = screen.getByRole('textbox', { name: 'Repository' })
      fireEvent.change(field, { target: { value: 'simonholmes001/voxa' } })
      fireEvent.keyDown(field, { key: 'Enter' })
    } },
  ]
  test.each(readers)('while a start runs, $name reads nothing and the start lands on its own board', async ({ press }) => { // FR14
    const slow = pending()
    const fetchMock = serve({ starts: [slow.reply] })
    await showBoard()
    fireEvent.click(screen.getByRole('button', { name: 'Other repository…' }))
    fireEvent.click(await ask(12))
    expect(await within(card(12)).findByText('Starting…')).toBeTruthy() // precondition: the start runs

    press()
    for (const name of ['Refresh', 'Show issues']) expect(screen.getByRole('button', { name }).getAttribute('aria-disabled')).toBe('true')
    expect(screen.getByRole('button', { name: /^simonholmes001\/voxa/ }).getAttribute('aria-disabled')).toBe('true')
    await slow.release(answer(201, { terminal: Started }))

    expect(posted(fetchMock, '/api/factory/board')).toEqual([{ repo: 'tinyrobotcompany/Switchboard' }])
    expect(screen.getByRole('heading', { name: /^Issues in/ }).textContent).toBe('Issues in tinyrobotcompany/Switchboard')
    expect(within(card(12)).getByText('Agent in Chief running')).toBeTruthy()
  })

  test('while a start runs, the board still says what it shows, never that it is reading', async () => { // FR14 FB3
    const slow = pending()
    serve({ starts: [slow.reply] })
    await showBoard()
    const status = screen.getByRole('status')
    const counts = status.textContent
    expect(counts).toContain('2 ready') // precondition: the counts are shown

    fireEvent.click(await ask(12))
    expect(await within(card(12)).findByText('Starting…')).toBeTruthy()

    expect(status.textContent).toBe(counts)
    expect(screen.queryByText('Reading issues from GitHub…')).toBeNull()
    await slow.release(answer(201, { terminal: Started }))
  })

  test('while a board read runs, no start can begin', async () => { // FR14
    const slow = pending()
    serve({ boards: [answer(200, board()), slow.reply] })
    await showBoard()
    await ask(12)

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))

    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Start' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    await slow.release(answer(200, board()))
    expect(within(card(12)).queryByText(/^Start an Agent in Chief/)).toBeNull() // the read closed the question
  })

  test('a started run says so, with focus on Open in Sessions, which opens its terminal', async () => { // FR15
    const fetchMock = serve()
    const onOpenRun = await showBoard()
    fireEvent.click(await ask(12))

    const open = await within(card(12)).findByRole('button', { name: 'Open in Sessions' })
    expect(within(card(12)).getByText('Agent in Chief running')).toBeTruthy()
    expect(within(card(12)).queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(open))
    expect(startButton(14).getAttribute('aria-disabled')).toBe('false')

    fireEvent.click(open)

    await waitFor(() => expect(onOpenRun).toHaveBeenCalledWith(Started))
    expect(fetchMock.mock.calls.some(([url]) => url === '/api/terminals')).toBe(true) // checked against a fresh list first
  })

  test('a run from the board opens the terminal the board names', async () => { // FR15
    serve({ boards: [answer(200, board({ runs: [{ issue: 12, terminal: Running }] }))] })
    const onOpenRun = await showBoard()

    fireEvent.click(within(card(12)).getByRole('button', { name: 'Open in Sessions' }))

    await waitFor(() => expect(onOpenRun).toHaveBeenCalledWith(Running))
  })

  const checks: { name: string; list: () => Reply; says: string }[] = [
    { name: 'that ended', list: () => listed([Started]), says: 'Its Agent in Chief has ended. Refresh to start another.' },
    { name: 'that cannot be checked', list: () => answer(500, {}), says: 'Could not check its Agent in Chief. Try again.' },
    { name: 'that cannot be checked as the list is unreadable', list: () => answer(200, { not: 'a list' }), says: 'Could not check its Agent in Chief. Try again.' },
  ]
  test.each(checks)('a run $name opens nothing and says so on its card', async ({ list, says }) => { // FR15
    serve({ boards: [answer(200, board({ runs: [{ issue: 12, terminal: Running }] }))], terminals: [list()] })
    const onOpenRun = await showBoard()

    fireEvent.click(within(card(12)).getByRole('button', { name: 'Open in Sessions' }))

    expect(await within(card(12)).findByText(says)).toBeTruthy()
    expect(onOpenRun).not.toHaveBeenCalled()
  })

  const refusals: { name: string; reply: () => Reply; says: string }[] = [
    { name: 'a refusal in words', reply: () => answer(409, { message: 'Two Agent in Chief runs are going. Start this one when one of them ends.' }),
      says: 'Two Agent in Chief runs are going. Start this one when one of them ends.' },
    { name: 'a failure in words', reply: () => answer(500, { message: 'The Agent in Chief could not be started: tmux did not answer' }),
      says: 'The Agent in Chief could not be started: tmux did not answer' },
    { name: 'a failure with no words', reply: () => answer(500, {}), says: 'Switchboard could not start the Agent in Chief. Try again.' },
    { name: 'no answer at all', reply: () => {
      const refused = Promise.reject(new TypeError('network'))
      refused.catch(() => {})
      return refused
    }, says: 'Switchboard could not start the Agent in Chief. Try again.' },
  ]
  test.each(refusals)('$name is shown on the card, with the question closed and focus on Start Agent in Chief', async ({ reply, says }) => { // FR15
    serve({ starts: [reply()] })
    await showBoard()

    fireEvent.click(await ask(12))

    expect(await within(card(12)).findByText(says)).toBeTruthy()
    expect(within(card(12)).queryByText(/^Start an Agent in Chief for #12\?/)).toBeNull()
    expect(document.activeElement).toBe(startButton(12))
    expect(startButton(12).getAttribute('aria-disabled')).toBe('false')
  })

  test('a board read clears the messages and takes the runs from the server', async () => { // FR15
    serve({ boards: [answer(200, board()), answer(200, board())], starts: [answer(409, { message: '#12 is not ready: PR #230 is a draft.' }), answer(201, { terminal: Started })] })
    await showBoard()
    fireEvent.click(await ask(12))
    await within(card(12)).findByText('#12 is not ready: PR #230 is a draft.')
    fireEvent.click(await ask(14))
    await within(card(14)).findByText('Agent in Chief running')

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    await waitFor(() => expect(screen.queryByText('Reading issues from GitHub…')).toBeNull())

    expect(screen.queryByText('#12 is not ready: PR #230 is a draft.')).toBeNull()
    expect(within(card(14)).queryByText('Agent in Chief running')).toBeNull() // the server's runs list does not name it
    expect(startButton(14)).toBeTruthy()
  })

  test('after a board read, focus stays on what read it, not on an old card', async () => { // FR15 FB32
    serve({ boards: [answer(200, board()), answer(200, board())], starts: [answer(409, { message: '#12 is not ready: PR #230 is a draft.' })] })
    await showBoard()
    fireEvent.click(await ask(12))
    await within(card(12)).findByText('#12 is not ready: PR #230 is a draft.')
    await waitFor(() => expect(document.activeElement).toBe(startButton(12))) // precondition: the refusal moved focus there
    const refresh = screen.getByRole('button', { name: 'Refresh' })
    refresh.focus()

    fireEvent.click(refresh)
    await waitFor(() => expect(screen.queryByText('Reading issues from GitHub…')).toBeNull())

    expect(startButton(12)).toBeTruthy()
    expect(document.activeElement).toBe(refresh)
  })

  test('a name refused from the field keeps the run just started on its card', async () => { // FR15 FB29
    serve({ boards: [answer(200, board()), answer(400, { message: 'Name the repository as owner/name.' })] })
    await showBoard()
    fireEvent.click(await ask(12))
    await within(card(12)).findByText('Agent in Chief running')
    fireEvent.click(await ask(14))
    await within(card(14)).findByText('Agent in Chief running')

    fireEvent.click(screen.getByRole('button', { name: 'Other repository…' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'bad name' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))
    await screen.findByText('Name the repository as owner/name.')

    for (const number of [12, 14]) {
      expect(within(card(number)).getByText('Agent in Chief running')).toBeTruthy()
      expect(within(card(number)).queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    }
  })

  test('a start whose answer names no terminal says how to open it, with focus on Refresh', async () => { // FR15 FB34
    serve({ starts: [answer(201, {})] })
    await showBoard()

    fireEvent.click(await ask(12))

    expect(await within(card(12)).findByText('Started, but Switchboard could not read its terminal. Refresh to open it in Sessions.')).toBeTruthy()
    expect(within(card(12)).getByText('Agent in Chief running')).toBeTruthy()
    expect(within(card(12)).queryByRole('button', { name: 'Start Agent in Chief' })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Refresh' })))
  })

  test('an Open in Sessions check that ends after a board read began changes nothing', async () => { // FR15
    const slow = pending()
    serve({ boards: [answer(200, board({ runs: [{ issue: 12, terminal: Running }] }))], terminals: [slow.reply] })
    const onOpenRun = await showBoard()
    fireEvent.click(within(card(12)).getByRole('button', { name: 'Open in Sessions' }))

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    await waitFor(() => expect(screen.queryByText('Reading issues from GitHub…')).toBeNull())
    await slow.release(listed([]))

    expect(onOpenRun).not.toHaveBeenCalled()
    expect(within(card(12)).queryByText('Its Agent in Chief has ended. Refresh to start another.')).toBeNull()
  })

  test('each card has its status line before it says anything, so the message is announced', async () => { // FR15
    serve({ starts: [answer(409, { message: '#12 is not ready: PR #230 is a draft.' })] })
    await showBoard()
    const status = card(12).querySelector('[aria-live="polite"]') as HTMLElement
    expect(status.textContent).toBe('') // there, and silent

    fireEvent.click(await ask(12))

    await waitFor(() => expect(status.textContent).toBe('#12 is not ready: PR #230 is a draft.'))
    expect(card(12).querySelector('[aria-live="polite"]')).toBe(status)
  })

  const unusable: { name: string; over: Record<string, unknown> }[] = [
    { name: 'runs that are not a list', over: { runs: 'none' } },
    { name: 'a run without its terminal', over: { runs: [{ issue: 12 }] } },
    { name: 'a run whose issue is not a number', over: { runs: [{ issue: '12', terminal: Running }] } },
    { name: 'a canStart that is not true or false', over: { canStart: 'yes' } },
    // Both now decide whether a start is offered, so an answer without them is never filled in (Codex, #241).
    { name: 'no runs', over: { runs: undefined } },
    { name: 'no canStart', over: { canStart: undefined } },
  ]
  test.each(unusable)('an answer with $name is a failure, not a broken page', async ({ over }) => { // FR11 FB34
    serve({ boards: [answer(200, board(over))] })
    render(<FactoryBoard signedIn shown onOpenRun={vi.fn()} />)
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText("GitHub's answer could not be read. Try again.")).toBeTruthy()
  })
})

/** A stand-in for the session overview: it says what it was asked to open. */
function FakeOverview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p>Opening {view.opening?.terminal ?? 'nothing'}</p>
}

describe('Open in Sessions from the Factory tab', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('shows Sessions with the run terminal selected', async () => { // FR15
    serve({ boards: [answer(200, board({ runs: [{ issue: 12, terminal: Running }] }))] })
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Factory/ }))
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    await screen.findByRole('heading', { name: /^Ready/ })

    fireEvent.click(within(card(12)).getByRole('button', { name: 'Open in Sessions' }))

    await waitFor(() => expect(screen.getByRole('tab', { name: /^Sessions/ }).getAttribute('aria-selected')).toBe('true'))
    expect(screen.getByText(`Opening ${Running}`)).toBeTruthy()
  })
})
