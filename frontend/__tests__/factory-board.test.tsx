import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { PlanTabs } from '../app/_plan/PlanTabs'
import { FactoryBoard } from '../app/_factory/FactoryBoard'
import { SignedIn } from './support/signedIn'

// FB1 to FB10, FB26 to FB28: the Factory tab. The server works out every status and message (one source); the page
// shows them, in words, and never as HTML.

const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })

const board = (over: Partial<Record<string, unknown>> = {}) => ({
  repository: 'tinyrobotcompany/Switchboard',
  readAt: '2026-12-22T14:05:09Z',
  truncated: false,
  counts: { ready: 2, inProgress: 1, needsDecision: 1, blocked: 1, notReady: 1 },
  items: [
    { number: 12, title: 'Ready P0', priority: 'P0', status: 'ready', reason: 'Ready for an agent', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/12', parent: { number: 165, title: 'Plan: from idea' } },
    { number: 14, title: 'Ready plain', priority: null, status: 'ready', reason: 'Ready for an agent', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/14', parent: null },
    { number: 13, title: 'Taken <b>bold</b>', priority: 'P1', status: 'inProgress', reason: 'PR #230 is a draft', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/13', parent: { number: 300, title: null } },
    { number: 20, title: 'Choose', priority: null, status: 'needsDecision', reason: 'A decision for you', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/20', parent: null },
    { number: 21, title: 'Waits', priority: 'P2', status: 'blocked', reason: 'Blocked by #168, #170', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/21', parent: null },
    { number: 22, title: 'Vague', priority: null, status: 'notReady', reason: 'No acceptance criteria', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/22', parent: null },
  ],
  runs: [], // FR11
  canStart: true,
  ...over,
})

const known = [
  { repository: 'tinyrobotcompany/Switchboard', uses: '2 agents · plan coding-factory' },
  { repository: 'simonholmes001/voxa', uses: 'plan voxa' },
]

type Reply = ReturnType<typeof answer> | Promise<ReturnType<typeof answer>>

/** Switchboard answering the factory's two requests; `boards` answers each board read in turn. */
function serve({ repositories = known, boards = [answer(200, board())] as Reply[] } = {}) {
  let read = 0
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/factory/repositories') return answer(200, { repositories })
    if (url === '/api/factory/board' && init?.method === 'POST') return boards[Math.min(read++, boards.length - 1)]
    if (url === '/api/plans') return answer(200, { plans: [] })
    return answer(404, {})
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const boardReads = (fetchMock: ReturnType<typeof serve>) =>
  fetchMock.mock.calls.filter(([url]) => url === '/api/factory/board').map(([, init]) => JSON.parse((init as RequestInit).body as string))

function showBoard() {
  render(<FactoryBoard signedIn shown />)
}

async function choose(repository: string) {
  fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${repository}`) }))
  await screen.findByRole('heading', { name: /^Ready/ })
}

describe('the Factory tab', () => {
  beforeEach(() => localStorage.clear())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('is the third tab, after Sessions and Plan, with ⌃3 shown', async () => { // FB1
    Object.defineProperty(navigator, 'platform', { configurable: true, value: 'MacIntel' })
    serve()
    render(<PlanTabs sessions={(view) => <SignedIn view={view} />} />)

    const tabs = screen.getAllByRole('tab')
    expect(tabs.map((tab) => tab.textContent?.replace(/[⌃⇧\d]|Ctrl/g, '').trim())).toEqual(['Sessions', 'Plan', 'Factory'])
    expect(tabs[2].getAttribute('aria-keyshortcuts')).toBe('Control+3')

    fireEvent.keyDown(window, { key: '3', code: 'Digit3', ctrlKey: true })
    expect(screen.getByRole('tab', { name: /^Factory/ }).getAttribute('aria-selected')).toBe('true')
    expect(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ })).toBeTruthy()
  })

  test('lists the repositories Switchboard knows, with what uses each', async () => { // FB2
    serve()
    showBoard()

    const first = await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ })
    expect(first.textContent).toContain('2 agents · plan coding-factory')
    expect(screen.getByRole('button', { name: /^simonholmes001\/voxa/ }).textContent).toContain('plan voxa')
    expect(screen.getByText('Choose a repository to see its open issues')).toBeTruthy() // FB8
  })

  test('clicking a repository reads its board', async () => { // FB2 FB18
    const fetchMock = serve()
    showBoard()

    await choose('tinyrobotcompany/Switchboard')

    expect(boardReads(fetchMock)).toEqual([{ repo: 'tinyrobotcompany/Switchboard' }])
  })

  test('groups the issues by status, in order, and leaves empty groups out', async () => { // FB4
    serve({ boards: [answer(200, board({ counts: { ready: 1, inProgress: 0, needsDecision: 0, blocked: 1, notReady: 0 }, items: [board().items[0], board().items[4]] }))] })
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent)).toEqual(['Ready (1)', 'Blocked (1)'])
  })

  test('all five groups appear in their order', async () => { // FB4
    serve()
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent))
      .toEqual(['Ready (2)', 'In progress (1)', 'Needs your decision (1)', 'Blocked (1)', 'Not ready (1)'])
    const ready = screen.getByRole('region', { name: 'Ready (2)' })
    expect(within(ready).getAllByRole('article').map((article) => within(article).getByText(/^#\d+$/).textContent)).toEqual(['#12', '#14'])
  })

  test('counts each status and says when it was read, in local 24-hour time', async () => { // FB3
    serve()
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    const status = screen.getByRole('status')
    expect(status.getAttribute('aria-live')).toBe('polite') // FB9
    expect(status.textContent).toContain('2 ready · 1 in progress · 1 needs your decision · 1 blocked · 1 not ready')
    const local = new Date('2026-12-22T14:05:09Z').toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
    expect(status.textContent).toContain(`Read at ${local}`)
  })

  test('each issue shows its number, title, priority, reason, parent and a safe link', async () => { // FB5 FB6 FB10
    serve()
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    const first = screen.getAllByRole('article')[0]
    expect(within(first).getByText('#12')).toBeTruthy()
    expect(within(first).getByText('Ready P0')).toBeTruthy()
    expect(within(first).getByText('P0')).toBeTruthy()
    expect(within(first).getByText('Ready for an agent')).toBeTruthy()
    expect(within(first).getByText('Part of #165 Plan: from idea')).toBeTruthy()
    const link = within(first).getByRole('link', { name: 'Open #12 on GitHub' })
    expect(link.textContent).toBe('Open #12 on GitHub') // FB5: the words shown are its name (WCAG 2.5.3)
    expect(link.getAttribute('aria-label')).toBeNull()
    expect(link.getAttribute('href')).toBe('https://github.com/tinyrobotcompany/Switchboard/issues/12')
    expect(link.getAttribute('target')).toBe('_blank')
    expect(link.getAttribute('rel')).toBe('noopener noreferrer')

    const taken = screen.getAllByRole('article')[2]
    expect(within(taken).getByText('Taken <b>bold</b>')).toBeTruthy() // shown as text, never HTML
    expect(taken.querySelector('b')).toBeNull()
    expect(within(taken).getByText('Part of #300')).toBeTruthy()
    expect(within(screen.getAllByRole('article')[1]).queryByText(/^P\d$/)).toBeNull() // no priority, none shown
  })

  test('a truncated list says so', async () => { // FB17
    serve({ boards: [answer(200, board({ truncated: true }))] })
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    expect(screen.getByText('Showing the first 200 open issues and pull requests')).toBeTruthy()
  })

  test('a repository with no open issues says so', async () => { // FB8
    serve({ boards: [answer(200, board({ items: [], counts: { ready: 0, inProgress: 0, needsDecision: 0, blocked: 0, notReady: 0 } }))] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText('tinyrobotcompany/Switchboard has no open issues')).toBeTruthy()
  })

  test('while reading, the controls are unavailable and it says so; Refresh reads again', async () => { // FB7
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    const fetchMock = serve({ boards: [answer(200, board()), slow] })
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Refresh' }).getAttribute('aria-disabled')).toBe('true')
    expect(screen.getByRole('button', { name: /^simonholmes001\/voxa/ }).getAttribute('aria-disabled')).toBe('true')
    await act(async () => release(answer(200, board({ counts: { ready: 9, inProgress: 0, needsDecision: 0, blocked: 0, notReady: 0 } }))))

    expect(boardReads(fetchMock)).toHaveLength(2)
    await waitFor(() => expect(screen.getByRole('status').textContent).toContain('9 ready'))
  })

  // FB32: one case per control that starts a read. The pressed control keeps focus, says it is unavailable, and a
  // second press starts nothing; the read then ends with focus still there.
  const starters: { name: string; readsFirst: number; press: () => Promise<HTMLElement> }[] = [
    { name: 'Refresh', readsFirst: 1, press: async () => {
      await choose('tinyrobotcompany/Switchboard')
      return screen.getByRole('button', { name: 'Refresh' })
    } },
    { name: 'a repository button', readsFirst: 0, press: async () => screen.findByRole('button', { name: /^simonholmes001\/voxa/ }) },
    { name: 'Show issues', readsFirst: 0, press: async () => {
      fireEvent.click(await screen.findByRole('button', { name: 'Other repository…' }))
      const field = screen.getByRole('textbox', { name: 'Repository' })
      await waitFor(() => expect(document.activeElement).toBe(field)) // the field takes focus when it opens (FB27)
      fireEvent.change(field, { target: { value: 'simonholmes001/voxa' } })
      return screen.getByRole('button', { name: 'Show issues' })
    } },
  ]
  test.each(starters)('pressing $name keeps the keyboard focus on it while the read runs', async ({ readsFirst, press }) => { // FB32
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    const fetchMock = serve({ boards: [...Array(readsFirst).fill(answer(200, board())), slow] })
    showBoard()
    const control = await press()
    const readsBefore = boardReads(fetchMock).length
    control.focus()
    expect(document.activeElement).toBe(control) // precondition: it had focus

    fireEvent.click(control)
    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy()
    expect(document.activeElement).toBe(control)
    expect((control as HTMLButtonElement).disabled).toBe(false) // a browser moves focus off a disabled button
    expect(control.getAttribute('aria-disabled')).toBe('true')
    fireEvent.click(control)
    await act(async () => release(answer(200, board())))

    expect(boardReads(fetchMock)).toHaveLength(readsBefore + 1)
    expect(document.activeElement).toBe(control)
    expect(control.getAttribute('aria-disabled')).toBe('false')
  })

  test('Try again hands the keyboard focus to Refresh before it goes away', async () => { // FB32
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    serve({ boards: [answer(503, { message: 'GitHub did not answer.' }), slow] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    const again = await screen.findByRole('button', { name: 'Try again' })
    again.focus()

    fireEvent.click(again)
    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull()
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Refresh' }))
    await act(async () => release(answer(200, board())))
  })

  test('Enter in the field while a read runs starts no second read', async () => { // FB7
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    const fetchMock = serve({ boards: [slow] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    fireEvent.click(screen.getByRole('button', { name: 'Other repository…' }))
    const field = screen.getByRole('textbox', { name: 'Repository' })
    fireEvent.change(field, { target: { value: 'simonholmes001/voxa' } })
    fireEvent.keyDown(field, { key: 'Enter' })
    expect(screen.getByRole('button', { name: 'Show issues' }).getAttribute('aria-disabled')).toBe('true')
    await act(async () => release(answer(200, board())))

    expect(boardReads(fetchMock)).toEqual([{ repo: 'tinyrobotcompany/Switchboard' }])
  })

  test('the repository shown last is remembered and read again when the tab opens', async () => { // FB2
    const fetchMock = serve()
    showBoard()
    await choose('simonholmes001/voxa')
    cleanup()

    showBoard()

    await screen.findByRole('heading', { name: /^Ready/ })
    expect(boardReads(fetchMock).at(-1)).toEqual({ repo: 'simonholmes001/voxa' })
  })

  test('Other repository… reads any owner/name, by button or Enter, and remembers it without listing it', async () => { // FB27
    const fetchMock = serve()
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: 'Other repository…' }))
    const field = screen.getByRole('textbox', { name: 'Repository' })
    expect(document.activeElement).toBe(field)

    fireEvent.change(field, { target: { value: 'tinyrobotcompany/Tempo' } })
    fireEvent.keyDown(field, { key: 'Enter' })
    await screen.findByRole('heading', { name: /^Ready/ })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))
    await waitFor(() => expect(boardReads(fetchMock)).toEqual([{ repo: 'tinyrobotcompany/Tempo' }, { repo: 'tinyrobotcompany/Tempo' }]))

    expect(screen.queryByRole('button', { name: /^tinyrobotcompany\/Tempo/ })).toBeNull()
    expect(localStorage.getItem('switchboard.factory.repository')).toBe('tinyrobotcompany/Tempo')
  })

  test('a refused name shows the server message beside the field', async () => { // FB19 FB27
    serve({ boards: [answer(400, { message: 'Name the repository as owner/name.' })] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: 'Other repository…' }))
    const field = screen.getByRole('textbox', { name: 'Repository' })
    fireEvent.change(field, { target: { value: 'nonsense' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))

    const message = await screen.findByText('Name the repository as owner/name.')
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toBe(message.id)
  })

  // FB29: the message beside the field belongs to the last read only. One case per way a later read can end.
  const laterReads: { name: string; reply: () => Reply }[] = [
    { name: 'a board', reply: () => answer(200, board()) },
    { name: 'a failure answer', reply: () => answer(503, { message: 'GitHub did not answer.' }) },
    { name: 'no answer at all', reply: () => {
      const refused = Promise.reject(new TypeError('network'))
      refused.catch(() => {}) // read only later, by the page
      return refused
    } },
  ]
  test.each(laterReads)('a later read that ends in $name clears the refused name beside the field', async ({ reply }) => { // FB29
    serve({ boards: [answer(400, { message: 'Name the repository as owner/name.' }), reply()] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: 'Other repository…' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'nonsense' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))
    await screen.findByText('Name the repository as owner/name.') // precondition: the field shows it

    fireEvent.click(screen.getByRole('button', { name: /^simonholmes001\/voxa/ }))
    await waitFor(() => expect(screen.queryByText('Reading issues from GitHub…')).toBeNull())

    expect(screen.queryByText('Name the repository as owner/name.')).toBeNull()
    expect(screen.getByRole('textbox', { name: 'Repository' }).getAttribute('aria-invalid')).toBeNull()
  })

  test('no repository known: it says what to do and the field is open', async () => { // FB28
    serve({ repositories: [] })
    showBoard()

    expect(await screen.findByText('No repository yet: start a plan or an agent in one, or choose Other repository…')).toBeTruthy()
    expect(screen.getByRole('textbox', { name: 'Repository' })).toBeTruthy()
  })

  test('a failure shows the server message and Try again reads again', async () => { // FB8 FB21
    const fetchMock = serve({ boards: [answer(503, { message: 'Log in to GitHub first: run gh auth login in a terminal, then try again.' }), answer(200, board())] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText('Log in to GitHub first: run gh auth login in a terminal, then try again.')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))

    await screen.findByRole('heading', { name: /^Ready/ })
    expect(boardReads(fetchMock)).toHaveLength(2)
  })

  test('a failure with no message still says something plain', async () => { // FB21
    serve({ boards: [answer(500, {})] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText("GitHub's answer could not be read. Try again.")).toBeTruthy()
  })

  test('nothing is read before sign-in or while the tab is hidden', async () => { // FB2
    const fetchMock = serve()
    localStorage.setItem('switchboard.factory.repository', 'o/n')
    const { rerender } = render(<FactoryBoard signedIn={false} shown />)
    rerender(<FactoryBoard signedIn shown={false} />)
    await act(async () => {})

    expect(fetchMock).not.toHaveBeenCalled()
    rerender(<FactoryBoard signedIn shown />)
    await waitFor(() => expect(boardReads(fetchMock)).toEqual([{ repo: 'o/n' }]))
  })

  test('before sign-in the tab offers nothing that could start a read', async () => { // FB33
    const fetchMock = serve()
    render(<FactoryBoard signedIn={false} shown />)
    await act(async () => {})

    expect(screen.getByText('Sign in to Switchboard to see the factory board.')).toBeTruthy()
    expect(screen.queryAllByRole('button')).toHaveLength(0)
    expect(screen.queryByRole('textbox')).toBeNull()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  test('signing in again starts afresh: the old board is not shown again, the remembered one is read anew', async () => { // FB33
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    const fetchMock = serve({ boards: [answer(200, board()), slow] })
    const { rerender } = render(<FactoryBoard signedIn shown />)
    await choose('tinyrobotcompany/Switchboard')

    rerender(<FactoryBoard signedIn={false} shown />)
    rerender(<FactoryBoard signedIn shown />)

    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /^Ready/ })).toBeNull()
    expect(boardReads(fetchMock)).toEqual([{ repo: 'tinyrobotcompany/Switchboard' }, { repo: 'tinyrobotcompany/Switchboard' }])
    await act(async () => release(answer(200, board())))
  })

  test('a read still running at sign-out changes nothing and is not remembered', async () => { // FB33
    let release: (value: ReturnType<typeof answer>) => void = () => {}
    const slow = new Promise<ReturnType<typeof answer>>((resolve) => { release = resolve })
    const fetchMock = serve({ boards: [slow] })
    const { rerender } = render(<FactoryBoard signedIn shown />)
    fireEvent.click(await screen.findByRole('button', { name: /^simonholmes001\/voxa/ }))
    expect(await screen.findByText('Reading issues from GitHub…')).toBeTruthy() // precondition: the read runs

    rerender(<FactoryBoard signedIn={false} shown />)
    await act(async () => release(answer(200, board())))
    rerender(<FactoryBoard signedIn shown />)
    await screen.findByRole('button', { name: /^simonholmes001\/voxa/ })

    expect(localStorage.getItem('switchboard.factory.repository')).toBeNull()
    expect(screen.getByText('Choose a repository to see its open issues')).toBeTruthy()
    expect(boardReads(fetchMock)).toHaveLength(1)
  })

  // FB34: one case per way an answer can fail to be a board. Each is a failure line, never a broken page.
  const unusable: { name: string; body: unknown }[] = [
    { name: 'no items', body: { ...board(), items: undefined } },
    { name: 'items that are not a list', body: { ...board(), items: 'none' } },
    { name: 'no counts', body: { ...board(), counts: undefined } },
    { name: 'a readAt that is not a time', body: { ...board(), readAt: 'never' } },
    { name: 'an item without its title', body: { ...board(), items: [{ number: 1, status: 'ready', reason: 'Ready for an agent' }] } },
    { name: 'an item that is not an object', body: { ...board(), items: [null] } },
    { name: 'a parent without its number', body: { ...board(), items: [{ ...board().items[1], parent: { title: 'Plan' } }] } },
    // Every field the page shows is checked, not only the ones it needs (a wrong type in any of them breaks rendering).
    { name: 'a priority that is not text', body: { ...board(), items: [{ ...board().items[1], priority: { name: 'P1' } }] } },
    { name: 'a parent title that is not text', body: { ...board(), items: [{ ...board().items[1], parent: { number: 3, title: {} } }] } },
    { name: 'a truncated flag that is not true or false', body: { ...board(), truncated: { yes: 1 } } },
    { name: 'a count that is not a number', body: { ...board(), counts: { ...board().counts, ready: {} } } },
    { name: 'a status the page does not know', body: { ...board(), items: [{ ...board().items[1], status: 'Ready' }] } },
    { name: 'a parent number that is not a whole number above 0', body: { ...board(), items: [{ ...board().items[1], parent: { number: -3, title: null } }] } },
    { name: 'a message of its own', body: { ...board(), items: 'x', message: 'Some text' } },
    { name: 'a count missing', body: { ...board(), counts: { ready: 2, inProgress: 1, needsDecision: 1, blocked: 1 } } },
    { name: 'a repository that is not owner/name', body: { ...board(), repository: 'javascript:alert(1)//x' } },
  ]

  // FB5: the link is built from the repository and the number, whatever url the answer carries.
  const links: { name: string; url: unknown }[] = [
    { name: 'a javascript: url', url: 'javascript:alert(1)' },
    { name: 'another site', url: 'https://example.com/tinyrobotcompany/Switchboard/issues/14' },
    { name: 'another issue', url: 'https://github.com/tinyrobotcompany/Switchboard/issues/999' },
    { name: 'no url', url: undefined },
  ]
  test.each(links)('an item carrying $name still links to its own issue on GitHub', async ({ url }) => { // FB5
    serve({ boards: [answer(200, { ...board(), items: [{ ...board().items[1], url }] })] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    const link = await screen.findByRole('link', { name: 'Open #14 on GitHub' })
    expect(link.getAttribute('href')).toBe('https://github.com/tinyrobotcompany/Switchboard/issues/14')
  })

  test('a repository list entry the page cannot show is left out, and the rest are shown', async () => { // FB34
    serve({ repositories: [{ uses: 'plan x' }, null, { repository: 'simonholmes001/voxa', uses: 'plan voxa' }] as never })
    showBoard()

    expect(await screen.findByRole('button', { name: /^simonholmes001\/voxa/ })).toBeTruthy()
    expect(screen.getAllByRole('button')).toHaveLength(2) // voxa and Other repository…
  })
  test.each(unusable)('an answer with $name is a failure, not a broken page', async ({ body }) => { // FB34
    serve({ boards: [answer(200, body)] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))

    expect(await screen.findByText("GitHub's answer could not be read. Try again.")).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeTruthy()
  })

  test('signing out hides the board and every control', async () => { // FB33
    serve()
    const { rerender } = render(<FactoryBoard signedIn shown />)
    await choose('tinyrobotcompany/Switchboard')
    expect(screen.getByRole('heading', { name: /^Ready/ })).toBeTruthy() // precondition: a board is shown

    rerender(<FactoryBoard signedIn={false} shown />)

    expect(screen.getByText('Sign in to Switchboard to see the factory board.')).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /^Ready/ })).toBeNull()
    expect(screen.queryAllByRole('button')).toHaveLength(0)
  })

  test('showing the tab again keeps what is on screen and reads nothing new', async () => { // FB2
    const fetchMock = serve({ boards: [answer(200, board()), answer(503, { message: 'GitHub found no repository o/b that you can read.' })] })
    const { rerender } = render(<FactoryBoard signedIn shown />)
    await choose('tinyrobotcompany/Switchboard')
    fireEvent.click(screen.getByRole('button', { name: 'Other repository…' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'o/b' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))
    await screen.findByText('GitHub found no repository o/b that you can read.')

    rerender(<FactoryBoard signedIn shown={false} />)
    rerender(<FactoryBoard signedIn shown />)
    await act(async () => {})

    expect(boardReads(fetchMock)).toHaveLength(2)
    expect(screen.getByText('GitHub found no repository o/b that you can read.')).toBeTruthy()
  })

  test('a failed re-read after an empty list is a failure, never "No repository yet"', async () => { // FB2 FB29
    let lists = 0
    const fetchMock = vi.fn(async (url: string) => {
      if (url === '/api/factory/repositories') return lists++ === 0 ? answer(200, { repositories: [] }) : answer(500, {})
      return answer(404, {})
    })
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<FactoryBoard signedIn shown />)
    expect(await screen.findByText(/^No repository yet/)).toBeTruthy() // precondition: the empty list was shown

    rerender(<FactoryBoard signedIn shown={false} />)
    rerender(<FactoryBoard signedIn shown />)

    expect(await screen.findByText('Switchboard could not read its repositories.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Read them again' })).toBeTruthy()
    expect(screen.queryByText(/^No repository yet/)).toBeNull()
  })

  test('showing the tab again reads the list again, and keeps the list shown when that read fails', async () => { // FB2
    let lists = 0
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/factory/repositories') return lists++ === 0 ? answer(200, { repositories: known }) : answer(500, {})
      if (url === '/api/factory/board' && init?.method === 'POST') return answer(200, board())
      return answer(404, {})
    })
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<FactoryBoard signedIn shown />)
    await choose('tinyrobotcompany/Switchboard')

    rerender(<FactoryBoard signedIn shown={false} />)
    rerender(<FactoryBoard signedIn shown />)
    await waitFor(() => expect(lists).toBe(2)) // precondition: the list was read again, and that read failed
    await act(async () => {})

    expect(screen.queryByText('Switchboard could not read its repositories.')).toBeNull()
    expect(screen.getByRole('button', { name: /^simonholmes001\/voxa/ })).toBeTruthy()
    expect(screen.getByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }).getAttribute('aria-pressed')).toBe('true')
  })

  test('a name refused from the field leaves the screen as it was', async () => { // FB27 FB19
    serve({ boards: [answer(200, board()), answer(400, { message: 'Name the repository as owner/name.' })] })
    showBoard()
    await choose('tinyrobotcompany/Switchboard')
    fireEvent.click(screen.getByRole('button', { name: 'Other repository…' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'not a repo' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))

    await screen.findByText('Name the repository as owner/name.')
    expect(screen.getByRole('heading', { name: /^Issues in/ }).textContent).toBe('Issues in tinyrobotcompany/Switchboard')
    expect(screen.getAllByRole('heading', { level: 3 })[0].textContent).toBe('Ready (2)')
  })

  test('a name refused from the field before any board was shown leaves the choose prompt', async () => { // FB27 FB8
    serve({ boards: [answer(400, { message: 'Name the repository as owner/name.' })] })
    showBoard()
    fireEvent.click(await screen.findByRole('button', { name: 'Other repository…' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Repository' }), { target: { value: 'not a repo' } })
    fireEvent.click(screen.getByRole('button', { name: 'Show issues' }))

    await screen.findByText('Name the repository as owner/name.')
    expect(screen.queryByRole('heading', { name: /^Issues in/ })).toBeNull()
    expect(screen.getByText('Choose a repository to see its open issues')).toBeTruthy()
  })

  test('a refused name from a button or the remembered one still says why, with Try again', async () => { // FB8 FB19
    localStorage.setItem('switchboard.factory.repository', 'bad name')
    serve({ boards: [answer(400, { message: 'Name the repository as owner/name.' })] })
    showBoard()

    expect(await screen.findByText('Name the repository as owner/name.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeTruthy()
    expect(screen.queryByRole('textbox', { name: 'Repository' })).toBeNull()
  })

  test('a repository list that cannot be read says so and can be read again, never "No repository yet"', async () => { // FB29
    let calls = 0
    const fetchMock = vi.fn(async (url: string) => {
      if (url === '/api/factory/repositories') return calls++ === 0 ? answer(500, {}) : answer(200, { repositories: known })
      return answer(404, {})
    })
    vi.stubGlobal('fetch', fetchMock)
    showBoard()

    expect(await screen.findByText('Switchboard could not read its repositories.')).toBeTruthy()
    expect(screen.queryByText(/No repository yet/)).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Read them again' }))

    expect(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ })).toBeTruthy()
  })

  test('Read them again hands the keyboard focus to Other repository… before it goes away', async () => { // FB32
    let calls = 0
    vi.stubGlobal('fetch', vi.fn(async (url: string) => {
      if (url === '/api/factory/repositories') return calls++ === 0 ? answer(500, {}) : answer(200, { repositories: known })
      return answer(404, {})
    }))
    showBoard()
    const again = await screen.findByRole('button', { name: 'Read them again' })
    again.focus()

    fireEvent.click(again)
    await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ })

    expect(screen.queryByRole('button', { name: 'Read them again' })).toBeNull()
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Other repository…' }))
  })

  test('every control is a real button or field, reachable by Tab', async () => { // FB9
    serve()
    showBoard()
    await choose('tinyrobotcompany/Switchboard')

    for (const control of [...screen.getAllByRole('button'), ...screen.getAllByRole('link')]) {
      expect(control.getAttribute('tabindex')).not.toBe('-1')
      expect(['BUTTON', 'A', 'INPUT']).toContain(control.tagName)
    }
  })

  // An expired session refuses the read with 401 or 403: the page says to sign in again, not that GitHub failed,
  // and offers no retry that cannot work.
  const refused = [
    { request: '/api/factory/board', status: 401, message: 'Could not read the issues. If Switchboard restarted, use the tab it opened.', retry: 'Try again' },
    { request: '/api/factory/board', status: 403, message: 'Could not read the issues. If Switchboard restarted, use the tab it opened.', retry: 'Try again' },
    { request: '/api/factory/repositories', status: 401, message: 'Could not read the repositories. If Switchboard restarted, use the tab it opened.', retry: 'Read them again' },
    { request: '/api/factory/repositories', status: 403, message: 'Could not read the repositories. If Switchboard restarted, use the tab it opened.', retry: 'Read them again' },
  ]
  test.each(refused)('$request refused with $status says to sign in again and offers no $retry', async ({ request, status, message, retry }) => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === request) return answer(status, {})
      if (url === '/api/factory/repositories') return answer(200, { repositories: known })
      if (url === '/api/factory/board' && init?.method === 'POST') return answer(200, board())
      return answer(404, {})
    })
    vi.stubGlobal('fetch', fetchMock)
    showBoard()
    if (request === '/api/factory/board') {
      fireEvent.click(await screen.findByRole('button', { name: /^tinyrobotcompany\/Switchboard/ }))
    }

    expect(await screen.findByText(message)).toBeTruthy()
    expect(screen.queryByRole('button', { name: retry })).toBeNull()
    expect(screen.queryByText("GitHub's answer could not be read. Try again.")).toBeNull()
    expect(screen.queryByText('Switchboard could not read its repositories.')).toBeNull()
  })
})
