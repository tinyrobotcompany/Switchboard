import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import Page from '../app/page'
import { OverviewView } from '../app/_overview/SessionOverview'
import { forgetAppearance } from '../app/_terminal/appearance'
import { forgetAlertSettings } from '../app/_overview/alerts'
import { buildOverview } from '../app/_overview/overview'
import type { SessionSnapshot } from '../app/_overview/types'

// The live terminal is tested on its own (terminal-view.test.tsx); here it only shows what the page asks of it.
vi.mock('../app/_terminal/TerminalView', () => ({
  default: ({ id, title, agent, needsYou, visible, onEnded, actions }: { id: string; title: string; agent?: string; needsYou?: boolean; visible: boolean; onEnded: () => void; actions?: React.ReactNode }) => (
    <div data-testid={`terminal ${id}`} data-visible={String(visible)} data-agent={agent} data-needs-you={String(Boolean(needsYou))}>
      {title}
      {actions}
      <button type="button" onClick={onEnded}>End {id}</button>
    </div>
  ),
}))

const now = new Date('2026-12-04T12:00:00Z')

const base = {
  title: null, worktreePath: null, model: null, startedAt: null, lastMessage: null, attention: null,
  needsAttention: false, agents: [], currentTool: null,
  totalTokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 96_000 },
} satisfies Partial<SessionSnapshot>

const sessions: SessionSnapshot[] = [
  { ...base, id: 'w', kind: 'claudeCode', projectDirectory: '/p/Weather_Station', gitBranch: 'fix/display-race',
    lastActivityAt: '2026-12-04T11:59:57Z', currentTool: { name: 'Bash', summary: 'sh scripts/test.sh' },
    lastMessage: { role: 'assistant', text: 'Red: display race reproduced.' } },
  { ...base, id: 'v', kind: 'codex', projectDirectory: '/p/Voxa', gitBranch: 'fix/transcript-retry',
    lastActivityAt: '2026-12-04T11:59:52Z', needsAttention: true,
    attention: { kind: 'permissionPrompt', detail: 'dotnet test backend/Voxa.sln' } },
]

describe('the overview page', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('the page connects to the stream and shows sessions as they arrive, without reloading', async () => {
    vi.useFakeTimers({ now, shouldAdvanceTime: true }) // The sessions are from "now"; the page reads the clock.
    const sources: FakeEventSource[] = []
    class FakeEventSource {
      listeners = new Map<string, (event: MessageEvent) => void>()
      onopen: (() => void) | null = null
      onerror: (() => void) | null = null
      constructor(public url: string) { sources.push(this) }
      addEventListener(type: string, listener: (event: MessageEvent) => void) { this.listeners.set(type, listener) }
      close() {}
    }
    vi.stubGlobal('EventSource', FakeEventSource)
    window.history.pushState(null, '', '/')

    render(<Page />)
    expect(screen.getByRole('heading', { level: 1, name: 'Switchboard' })).toBeDefined()
    expect(screen.getByText('Connecting…')).toBeDefined()
    await waitFor(() => expect(sources).toHaveLength(1))

    act(() => {
      sources[0].onopen?.()
      sources[0].listeners.get('snapshot')?.(new MessageEvent('snapshot', { data: JSON.stringify(sessions) }))
    })

    expect(sources[0].url).toBe('/api/events')
    expect(screen.getByText('Live')).toBeDefined()
    expect(screen.getByRole('region', { name: 'Needs you (1)' })).toBeDefined()
    expect(within(screen.getByRole('main')).getByText('fix/display-race')).toBeDefined()
    vi.useRealTimers()
  })

  test('a refused start-up link stops before connecting and says so', async () => {
    const connectAttempts = vi.fn()
    vi.stubGlobal('EventSource', connectAttempts)
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401 }))
    window.history.pushState(null, '', '/#token=stale')

    render(<Page />)

    await waitFor(() => expect(screen.getByText('Signed out')).toBeDefined())
    expect(connectAttempts).not.toHaveBeenCalled()
  })

  test('needs-you sessions are highlighted first, the others are cards grouped by project', () => {
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" />)

    const needsYou = screen.getByRole('region', { name: 'Needs you (1)' })
    expect(within(needsYou).getByText('Permission requested')).toBeDefined()
    expect(within(needsYou).getByText('dotnet test backend/Voxa.sln')).toBeDefined()
    expect(within(needsYou).getByText('Codex')).toBeDefined()

    const weather = screen.getByRole('region', { name: 'Weather_Station' })
    const card = within(weather).getByRole('article')
    for (const text of ['Claude Code', 'fix/display-race', 'Working', 'Bash: sh scripts/test.sh', 'Red: display race reproduced.', '96k tokens', '3s ago']) {
      expect(within(card).getByText(text)).toBeDefined()
    }
    expect(screen.getByText('Live')).toBeDefined()
  })

  test('the sidebar says how many sessions need Simon, also to a screen reader', () => {
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" />)

    const sidebar = screen.getByRole('navigation', { name: 'Sessions' })
    expect(within(sidebar).getByRole('button', { name: 'Overview, 1 needs you' })).toBeDefined()
  })

  test('the page lists the terminals Switchboard started in the sidebar', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
      { id: '6f1c 1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
    ]) }))
    window.history.pushState(null, '', '/')

    render(<Page />)

    const sidebar = screen.getByRole('navigation', { name: 'Sessions' })
    await within(sidebar).findByRole('heading', { name: 'Working (1)' }) // Starting counts as working (Simon, 2026-12-09).
    expect(within(sidebar).getByRole('button', { name: 'Overview' }).getAttribute('aria-current')).toBe('page')
    expect(within(sidebar).getByRole('button', { name: 'Codex in Voxa' })).toBeDefined()
  })

  test('an agent opens beside the sidebar, and stays connected while Simon looks elsewhere', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
      { id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
      { id: 't2', agent: 'claudeCode', projectDirectory: '/p/Weather_Station', startedAt: '2026-12-06T09:00:00+00:00' },
    ]) })
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')
    render(<Page />)
    const sidebar = await screen.findByRole('navigation', { name: 'Sessions' })
    await within(sidebar).findByRole('button', { name: 'Codex in Voxa' })

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))

    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
    expect(screen.getByTestId('terminal t1').textContent).toContain('Codex · Voxa')
    expect(screen.queryByRole('main')).toBeNull() // The overview is hidden behind the terminal.
    expect(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }).getAttribute('aria-current')).toBe('page')

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Claude Code in Weather_Station' }))
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('false') // Still there, so still connected.
    expect(screen.getByTestId('terminal t2').dataset.visible).toBe('true')

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Overview' }))
    expect(screen.getByRole('main')).toBeDefined()
    expect(screen.getByTestId('terminal t2').dataset.visible).toBe('false')

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    expect(screen.getAllByTestId('terminal t1')).toHaveLength(1) // The same view, not a second connection.
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
  })

  test('an agent can be ended from its own terminal, after Simon confirms', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    const fetchMock = vi.fn((url: string, init?: RequestInit) => Promise.resolve(init?.method === 'DELETE'
      ? { ok: true, status: 204 }
      : { ok: true, json: () => Promise.resolve([{ id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' }]) }))
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')
    render(<Page />)
    const sidebar = await screen.findByRole('navigation', { name: 'Sessions' })
    fireEvent.click(await within(sidebar).findByRole('button', { name: 'Codex in Voxa' }))
    const terminal = screen.getByTestId('terminal t1')

    fireEvent.click(within(terminal).getByRole('button', { name: 'End agent' }))
    fireEvent.click(within(terminal).getByRole('button', { name: 'Yes, end it' }))

    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith('/api/terminals/t1', { method: 'DELETE', credentials: 'same-origin' }))
  })

  test('when an agent ends, its terminal leaves the page and the overview comes back', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
      { id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
    ]) })
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')
    render(<Page />)
    const sidebar = await screen.findByRole('navigation', { name: 'Sessions' })
    fireEvent.click(await within(sidebar).findByRole('button', { name: 'Codex in Voxa' }))
    const calls = fetchMock.mock.calls.length

    fireEvent.click(screen.getByRole('button', { name: 'End t1' }))

    expect(screen.queryByTestId('terminal t1')).toBeNull()
    expect(screen.getByRole('main')).toBeDefined()
    expect(fetchMock.mock.calls.length).toBe(calls + 1) // The list is read again, so the agent leaves it too.
  })

  test('the terminal list stays current while the page is open', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    const terminal = { id: 't', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' }
    let terminalReads = 0
    const fetchMock = vi.fn((url: string) => {
      if (url !== '/api/terminals') return Promise.resolve({ ok: true, json: () => Promise.resolve({ remaining: 0 }) })
      terminalReads++
      return Promise.resolve({ ok: true, json: () => Promise.resolve(terminalReads === 1 ? [] : [{ ...terminal }]) })
    })
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')

    const { unmount } = render(<Page />)
    await waitFor(() => expect(terminalReads).toBe(1))
    expect(screen.queryByRole('button', { name: 'Codex in Voxa' })).toBeNull()

    await act(() => vi.advanceTimersByTimeAsync(5000))

    expect(await screen.findByRole('button', { name: 'Codex in Voxa' })).toBeDefined()
    unmount()
    await act(() => vi.advanceTimersByTimeAsync(10000))
    expect(terminalReads).toBe(2) // No refresh after leaving the page.
    vi.useRealTimers()
  })

  test('a session Switchboard runs opens its terminal from its card', () => {
    const onOpen = vi.fn()
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" terminals={terminals} onOpen={onOpen} />)

    const card = within(screen.getByRole('region', { name: 'Weather_Station' })).getByRole('article')
    fireEvent.click(within(card).getByRole('button', { name: 'Open terminal' }))

    expect(onOpen).toHaveBeenCalledWith('t1')
    const elsewhere = within(screen.getByRole('region', { name: 'Needs you (1)' })).getByRole('article')
    expect(within(elsewhere).queryByRole('button', { name: 'Open terminal' })).toBeNull() // Runs outside Switchboard.
  })

  test('the sidebar lists only the agents Switchboard runs, by what they need from Simon (Simon, 2026-12-10)', () => {
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" terminals={terminals} />)

    const sidebar = screen.getByRole('navigation', { name: 'Sessions' })
    expect(within(sidebar).getAllByRole('heading').map((h) => h.textContent)).toEqual(['Working (1)'])
    expect(within(sidebar).getByRole('button', { name: 'Claude Code in Weather_Station' })).toBeDefined()
    expect(within(sidebar).queryByRole('button', { name: 'Codex in Voxa' })).toBeNull() // Runs elsewhere: on the overview.
    expect(within(sidebar).getByRole('button', { name: 'Overview, 1 needs you' })).toBeDefined() // It still counts there.
  })

  test('a session running elsewhere opens its details from its card', () => {
    const onDetails = vi.fn()
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" onDetails={onDetails} />)

    fireEvent.click(within(within(screen.getByRole('region', { name: 'Weather_Station' })).getByRole('article')).getByRole('button', { name: 'Details' }))

    expect(onDetails.mock.calls).toEqual([['w']])
  })

  test('while a session\'s details are shown, Overview is not marked as the page on screen (Codex review of #129)', () => {
    render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)

    expect(screen.getByRole('button', { name: 'Overview, 1 needs you' }).getAttribute('aria-current')).toBeNull()
  })

  // Simon, 2026-12-10: an agent he stopped while watching went to Quiet. Opening it reads the reply; it is still his turn.
  test('a stopped agent stays Your turn once Simon opens it; only its new-reply mark goes, also after a reload', () => {
    localStorage.clear()
    const done = sessions.map((x) => (x.id === 'w' ? { ...x, currentTool: null, attention: { kind: 'finished' as const, detail: null } } : x))
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    const view = (selected: string | null) => <OverviewView overview={buildOverview(done, now)} now={now} status="live" terminals={terminals} selected={selected} />
    const headings = () => within(screen.getByRole('navigation', { name: 'Sessions' })).getAllByRole('heading').map((h) => h.textContent)
    const word = () => screen.getByRole('button', { name: 'Claude Code in Weather_Station' }).getAttribute('aria-describedby')
    const said = () => document.getElementById(word() ?? '')?.textContent

    const { rerender, unmount } = render(view(null))
    expect(headings()).toEqual(['Your turn (1)'])
    expect(said()).toMatch(/^New reply · /)

    rerender(view('t1'))
    rerender(view(null))
    expect(headings()).toEqual(['Your turn (1)'])
    expect(said()).toMatch(/^Your turn · /)

    unmount()
    render(view(null))
    expect(said()).toMatch(/^Your turn · /)
  })

  test('the details of a session say what it waits for, and continue it in Switchboard', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 201, json: () => Promise.resolve({ id: 'new-1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-04T12:00:00Z', sessionId: 'v' }) })
    vi.stubGlobal('fetch', fetchMock)
    const onStarted = vi.fn()
    render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" onStarted={onStarted} />)

    const details = screen.getByRole('region', { name: 'Voxa' })
    expect(within(details).getAllByText('Permission requested').length).toBeGreaterThan(0)
    expect(within(details).getByText('dotnet test backend/Voxa.sln')).toBeDefined()
    expect(within(details).getByText(/close it there first/i)).toBeDefined()
    expect(screen.queryByRole('main')).toBeNull() // The overview is hidden behind the details.

    fireEvent.click(within(details).getByRole('button', { name: "I've closed it" })) // Voxa was active seconds ago.
    fireEvent.click(within(details).getByRole('button', { name: 'Continue in terminal' }))

    await waitFor(() => expect(onStarted).toHaveBeenCalledWith('new-1'))
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === 'POST')
    expect(JSON.parse(post?.[1].body)).toEqual({ resume: 'v' })
  })

  test("the details show the agents' reports as cards (issue #40)", () => {
    const fields = [{ name: 'AGENT', value: 'tests' }, { name: 'Changes', value: '- one' }, { name: 'Risks and readiness', value: 'ready' }]
    const reported = sessions.map((x) => x.id === 'v' ? { ...x, reports: [{ agentId: null, timestamp: '2026-12-04T11:59:00Z', fields, partial: true }] } : x)
    render(<OverviewView overview={buildOverview(reported, now)} sessions={reported} status="live" details="v" />)

    const details = screen.getByRole('region', { name: 'Voxa' })
    expect(within(details).getByRole('heading', { name: 'Reports (1)' })).toBeDefined()
    expect(within(details).getByRole('article', { name: 'Report from tests' })).toBeDefined()
  })

  test('the last message is shown as formatted text, with links opening a new tab', () => {
    const formatted = sessions.map((x) => x.id === 'v'
      ? { ...x, lastMessage: { role: 'assistant' as const, text: '**Yes.** Run `dotnet test`.\n\n| Item | State |\n|---|---|\n| CI | green |\n\nSee [the settings](https://github.com/example/settings).' } }
      : x)
    render(<OverviewView overview={buildOverview(formatted, now)} sessions={formatted} status="live" details="v" />)

    const details = screen.getByRole('region', { name: 'Voxa' })
    expect(within(details).getByText('Yes.').tagName).toBe('STRONG')
    expect(within(details).getByText('dotnet test').tagName).toBe('CODE')
    expect(within(details).getByRole('table')).toBeDefined()
    const link = within(details).getByRole('link', { name: 'the settings' })
    expect([link.getAttribute('target'), link.getAttribute('rel')]).toEqual(['_blank', 'noopener noreferrer'])
    expect(within(details).queryByText(/\*\*/)).toBeNull()
  })

  test('while another tab is shown the overview keeps its terminals connected but hidden, so none is refitted', () => {
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    const view = (hidden: boolean) => <OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" terminals={terminals} opened={['t1']} selected="t1" hidden={hidden} />
    const { rerender } = render(view(true))
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('false')
    rerender(view(false))
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
  })

  test('the overview reports, for the tabs above it, the agents needing Simon as the window title counts them, the folders worked in, and its terminals', async () => {
    const onSummary = vi.fn()
    // Voxa waits for Simon but runs elsewhere: the title and the sidebar count only Switchboard's own terminals.
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" onSummary={onSummary} />)
    // The folders are those New agent offers as recent projects: the sessions grouped by folder, then the terminals.
    await waitFor(() => expect(onSummary).toHaveBeenLastCalledWith({ needsYou: 0, recentProjects: ['/p/Weather_Station'], terminals: [], terminalsReadAt: 0 }))

    const terminals = [{ id: 't2', agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T11:00:00Z', sessionId: 'v' }]
    rerender(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" terminals={terminals} onSummary={onSummary} />)
    await waitFor(() => expect(onSummary).toHaveBeenLastCalledWith({ needsYou: 1, recentProjects: ['/p/Weather_Station', '/p/Voxa'], terminals: ['t2'], terminalsReadAt: 0 }))
    // #197: when the latest read failed, or none was made, the Plan tab is told nothing about which terminals run.
    rerender(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" terminals={[]} terminalsReadAt={null} onSummary={onSummary} />)
    await waitFor(() => expect(onSummary).toHaveBeenLastCalledWith({ needsYou: 0, recentProjects: ['/p/Weather_Station'], terminals: null, terminalsReadAt: null }))
  })

  test('a reply that arrives while the overview is hidden behind another tab stays unread', () => {
    localStorage.removeItem('switchboard.seen')
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    render(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" terminals={terminals} opened={['t1']} selected="t1" hidden />)
    expect(JSON.parse(localStorage.getItem('switchboard.seen') ?? '{}')).toEqual({})
  })

  test('opening a terminal from a notification while the overview is hidden asks the tabs to show it', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    forgetAlertSettings() // The settings are read once per page; read them again.
    const shown: { onclick: (() => void) | null }[] = []
    vi.stubGlobal('Notification', class {
      static permission = 'granted'
      onclick: (() => void) | null = null
      constructor() { shown.push(this) }
      close() {}
    })
    const onShow = vi.fn()
    const onOpen = vi.fn()
    const terminals = [{ id: 't2', agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T11:00:00Z', sessionId: 'v' }]
    const calm = sessions.map((s) => ({ ...s, needsAttention: false, attention: null }))
    const view = (list: SessionSnapshot[]) => <OverviewView overview={buildOverview(list, now)} now={now} sessions={list} status="live" terminals={terminals} hidden onShow={onShow} onOpen={onOpen} />
    const { rerender } = render(view(calm))
    rerender(view(sessions))

    shown[0].onclick?.()

    expect(onShow).toHaveBeenCalled()
    expect(onOpen).toHaveBeenCalledWith('t2')
    localStorage.removeItem('switchboard.alerts')
    forgetAlertSettings()
  })

  test('a session running here has Terminal and Details, and its terminal stays connected on Details', () => {
    const terminals = [{ id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' }]
    render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" terminals={terminals} opened={['t1']} selected="t1" />)

    fireEvent.click(screen.getByRole('tab', { name: 'Details' }))

    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('false') // Hidden, still connected.
    const details = screen.getByRole('region', { name: 'Weather_Station' })
    expect(within(details).getByText('Runs in a terminal here')).toBeDefined()
    expect(within(details).queryByRole('button', { name: 'Continue in terminal' })).toBeNull()

    fireEvent.click(screen.getByRole('tab', { name: 'Terminal' }))
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
  })

  test('an active agent graph is inspectable beside the live terminal without a Sub-agents tab', () => {
    const tokens = { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 5000 }
    const sub = {
      id: 'a1', description: 'review:0', agentType: 'workflow-subagent', model: 'claude-opus-5-5', workflowRunId: 'wf_1',
      workflowPhase: 'Review', workflowName: 'skill-audit', startedAt: now.toISOString(), lastActivityAt: now.toISOString(), tokens,
      currentTool: { name: 'Read', summary: 'SKILL.md' }, lastMessage: null, attention: { kind: 'questionToSimon' as const, detail: 'Proceed with review?' }, finished: false,
    }
    const withAgents = sessions.map((x) => x.id === 'w' ? { ...x, agents: [sub, { ...sub, id: 'a2', description: 'judge:0', finished: true }], reports: [
      { agentId: 'a1', timestamp: null, partial: false, fields: [{ name: 'AGENT', value: 'Review result' }] },
    ] } : x)
    const terminals = [
      { id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' },
      { id: 't2', agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T11:00:00Z', sessionId: 'v' },
    ]
    render(<OverviewView overview={buildOverview(withAgents, now)} now={now} sessions={withAgents} status="live" terminals={terminals}
      opened={['t1', 't2']} selected="t1" beside="t2" />)
    const codexPane = screen.getByRole('region', { name: 'Codex · Voxa, beside' })
    expect(within(codexPane).queryByRole('tab', { name: /Sub-agents/ })).toBeNull() // Codex has none to show.

    expect(screen.queryByRole('tab', { name: /Sub-agents/ })).toBeNull()
    const graph = screen.getByRole('region', { name: 'Active agent graph' })
    expect(within(graph).getByText('1 active agent')).toBeDefined()
    fireEvent.click(within(graph).getByRole('button', { name: 'Inspect review:0' }))
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
    expect(within(graph).getByText('Read: SKILL.md')).toBeDefined()
    fireEvent.click(within(graph).getByText('Captured reports (1)'))
    expect(within(graph).getByText('Review result')).toBeDefined()

    const [details] = screen.getAllByRole('tab', { name: 'Details' }) // The main pane's, before the one beside.
    fireEvent.click(details)
    expect(details.getAttribute('aria-selected')).toBe('true')
    expect(within(screen.getByRole('region', { name: 'Weather_Station' })).getByRole('region', { name: 'Active agent graph' })).toBeDefined()
    fireEvent.click(screen.getAllByRole('tab', { name: 'Terminal' })[0])
    expect(screen.getByTestId('terminal t1').dataset.visible).toBe('true')
  })

  test('a session active in the last 10 minutes cannot be continued until Simon says it is closed elsewhere', () => {
    render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)
    const details = screen.getByRole('region', { name: 'Voxa' })
    const continueButton = within(details).getByRole('button', { name: 'Continue in terminal' })

    expect(continueButton).toHaveProperty('disabled', true)
    expect(within(details).getByText('Still active in another terminal (last activity 8s ago). Close it there first.')).toBeDefined()

    fireEvent.click(within(details).getByRole('button', { name: "I've closed it" }))

    expect(continueButton).toHaveProperty('disabled', false)
  })

  test('the guard comes back when the session is active again, or for another session', () => {
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)
    fireEvent.click(screen.getByRole('button', { name: "I've closed it" }))
    expect(screen.queryByRole('button', { name: "I've closed it" })).toBeNull()

    const active = sessions.map((x) => (x.id === 'v' ? { ...x, lastActivityAt: '2026-12-04T11:59:58Z' } : x))
    rerender(<OverviewView overview={buildOverview(active, now)} sessions={active} status="live" details="v" />)
    expect(screen.getByRole('button', { name: 'Continue in terminal' })).toHaveProperty('disabled', true) // It ran again.

    rerender(<OverviewView overview={buildOverview(active, now)} sessions={active} status="live" details="w" />)
    expect(screen.getByRole('button', { name: "I've closed it" })).toBeDefined() // Another session asks again.
  })

  test('a session quiet for longer can be continued at once', () => {
    const quiet = sessions.map((x) => (x.id === 'v' ? { ...x, lastActivityAt: '2026-12-04T11:30:00Z' } : x))
    render(<OverviewView overview={buildOverview(quiet, now)} sessions={quiet} status="live" details="v" />)

    expect(screen.getByRole('button', { name: 'Continue in terminal' })).toHaveProperty('disabled', false)
    expect(screen.queryByRole('button', { name: "I've closed it" })).toBeNull()
  })

  test('the details show the recent conversation, formatted, and read it again when the session changes', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(url === '/api/sessions/v/messages'
      ? { ok: true, json: () => Promise.resolve([
          { role: 'user', text: 'Retry the upload', at: '2026-12-04T11:58:00Z' },
          { role: 'assistant', text: 'Added a **failing test** first.', at: '2026-12-04T11:59:00Z' },
        ]) }
      : { ok: false, status: 404, json: () => Promise.resolve({}) }))
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)

    const conversation = await screen.findByRole('list', { name: 'Recent conversation' })
    const messages = within(conversation).getAllByRole('listitem')
    expect(messages.map((m) => within(m).getByText(/^(You|Codex)$/).textContent)).toEqual(['You', 'Codex'])
    expect(within(messages[1]).getByText('failing test').tagName).toBe('STRONG')

    const later = sessions.map((x) => (x.id === 'v' ? { ...x, lastActivityAt: '2026-12-04T11:59:59Z' } : x))
    rerender(<OverviewView overview={buildOverview(later, now)} sessions={later} status="live" details="v" />)
    await waitFor(() => expect(fetchMock.mock.calls.filter(([url]) => url === '/api/sessions/v/messages')).toHaveLength(2))
  })

  test('a new message without a time also refreshes the conversation', async () => {
    const fetchMock = vi.fn(() => Promise.resolve({ ok: true, json: () => Promise.resolve([]) }))
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))

    const untimed = sessions.map((x) => (x.id === 'v' ? { ...x, lastMessage: { role: 'assistant' as const, text: 'A line without a time' } } : x))
    rerender(<OverviewView overview={buildOverview(untimed, now)} sessions={untimed} status="live" details="v" />)

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
  })

  test('every update of the session reads the conversation again, even one that looks the same', async () => {
    const fetchMock = vi.fn(() => Promise.resolve({ ok: true, json: () => Promise.resolve([]) }))
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))

    const repeated = sessions.map((x) => (x.id === 'v' ? { ...x } : x)) // A new update with the same visible fields.
    rerender(<OverviewView overview={buildOverview(repeated, now)} sessions={repeated} status="live" details="v" />)

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
  })

  test('switching sessions never shows the previous session\'s conversation', async () => {
    let answerW: (value: unknown) => void = () => {}
    vi.stubGlobal('fetch', vi.fn((url: string) => url === '/api/sessions/v/messages'
      ? Promise.resolve({ ok: true, json: () => Promise.resolve([{ role: 'user', text: 'Voxa secret plan', at: null }]) })
      : new Promise((resolve) => { answerW = resolve })))
    const { rerender } = render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" />)
    await screen.findByText('Voxa secret plan')

    rerender(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="w" />)

    expect(screen.queryByText('Voxa secret plan')).toBeNull() // Not even while Weather_Station's is still loading.
    answerW({ ok: true, json: () => Promise.resolve([]) })
  })

  test('a continue that fails says why and starts nothing', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404, json: () => Promise.resolve({ error: 'Switchboard does not show that session.' }) }))
    const onStarted = vi.fn()
    render(<OverviewView overview={buildOverview(sessions, now)} sessions={sessions} status="live" details="v" onStarted={onStarted} />)

    fireEvent.click(screen.getByRole('button', { name: "I've closed it" }))
    fireEvent.click(screen.getByRole('button', { name: 'Continue in terminal' }))

    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe('Switchboard does not show that session.'))
    expect(onStarted).not.toHaveBeenCalled()
  })

  test('sessions quiet for over a day are on the overview under Earlier, with a button for older ones', () => {
    const old = sessions.map((x) => (x.id === 'w' ? { ...x, lastActivityAt: '2026-12-02T09:00:00Z', currentTool: null } : x))
    const onLoadOlder = vi.fn()
    render(<OverviewView overview={buildOverview(old, now)} status="live" olderRemaining={37} onLoadOlder={onLoadOlder} />)

    const earlier = screen.getByRole('region', { name: 'Earlier' })
    expect(within(earlier).getByText('Weather_Station')).toBeDefined()
    expect(screen.queryByRole('region', { name: 'Weather_Station' })).toBeNull() // Not with the last day's projects.

    fireEvent.click(within(earlier).getByRole('button', { name: 'Load older sessions (37 more)' }))
    expect(onLoadOlder).toHaveBeenCalledOnce()
  })

  test('with no older sessions left there is nothing to load', () => {
    render(<OverviewView overview={buildOverview(sessions, now)} status="live" olderRemaining={0} />)

    expect(screen.queryByRole('button', { name: /Load older sessions/ })).toBeNull()
  })

  test('the page asks how many older sessions there are, and loads a page of them on request', async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    let remaining = 37
    const fetchMock = vi.fn((url: string, init?: RequestInit) => {
      if (url === '/api/sessions/older' && init?.method === 'POST') {
        remaining -= 20
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ loaded: 20, remaining }) })
      }
      if (url === '/api/sessions/older') return Promise.resolve({ ok: true, json: () => Promise.resolve({ remaining }) })
      return Promise.resolve({ ok: true, status: 204, json: () => Promise.resolve([]) })
    })
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')
    render(<Page />)

    fireEvent.click(await screen.findByRole('button', { name: 'Load older sessions (37 more)' }))

    expect(await screen.findByRole('button', { name: 'Load older sessions (17 more)' })).toBeDefined()
    expect(fetchMock).toHaveBeenCalledWith('/api/sessions/older', { method: 'POST', credentials: 'same-origin' })
  })

  test('an expired start-up link says how to get in again', () => {
    render(<OverviewView overview={buildOverview([], now)} status="signed-out" />)

    expect(screen.getByText('This start-up link is no longer valid. Open the link Switchboard printed when it started.')).toBeDefined()
  })

  test('a tab left open when Switchboard restarted says to use the new one, and offers no new agent', () => {
    render(<OverviewView overview={buildOverview([], now)} status="restarted" />)

    expect(screen.getByText('Signed out')).toBeDefined()
    expect(screen.getByRole('alert').textContent).toBe(
      'Switchboard restarted, so this tab is signed out. Use the tab Switchboard opened when it started, or open the link it printed, then close this one.',
    )
    expect(screen.queryByRole('button', { name: 'New agent' })).toBeNull()
  })

  test('a server that cannot be reached during sign-in says how to try again', () => {
    render(<OverviewView overview={buildOverview([], now)} status="unreachable" />)

    expect(screen.getByText('Could not reach Switchboard. Open the start-up link again.')).toBeDefined()
  })

  test('a project folder with spaces still names its section', () => {
    const spaced = [{ ...sessions[0], id: 'x', projectDirectory: '/p/My Project' }]

    render(<OverviewView overview={buildOverview(spaced, now)} status="live" />)

    expect(screen.getByRole('region', { name: 'My Project' })).toBeDefined()
  })

  test('without sessions the page says so', () => {
    render(<OverviewView overview={buildOverview([], now)} status="live" />)

    expect(screen.getByText('No sessions in the last 24 hours.')).toBeDefined()
  })

  test('each terminal is told its agent and whether it needs Simon, and the tab title counts those that do (Simon, 2026-12-12)', () => {
    const terminals = [
      { id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' },
      { id: 't2', agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T11:00:00Z', sessionId: 'v' },
    ]
    render(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" terminals={terminals} opened={['t1', 't2']} selected="t1" />)

    expect([screen.getByTestId('terminal t1').dataset.agent, screen.getByTestId('terminal t1').dataset.needsYou]).toEqual(['claudeCode', 'false'])
    expect([screen.getByTestId('terminal t2').dataset.agent, screen.getByTestId('terminal t2').dataset.needsYou]).toEqual(['codex', 'true'])
    expect(document.title).toBe('(1) Switchboard')
    expect(screen.getByRole('button', { name: 'Alerts' })).toBeDefined()
  })
})

describe('split view: two terminals side by side (Simon, 2026-12-12)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const twoAgents = async () => {
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
      { id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
      { id: 't2', agent: 'claudeCode', projectDirectory: '/p/Weather_Station', startedAt: '2026-12-06T09:00:00+00:00' },
    ]) }))
    window.history.pushState(null, '', '/')
    render(<Page />)
    const sidebar = await screen.findByRole('navigation', { name: 'Sessions' })
    await within(sidebar).findByRole('button', { name: 'Codex in Voxa' })
    return sidebar
  }
  const visible = (id: string) => screen.queryByTestId(`terminal ${id}`)?.dataset.visible === 'true'
  const beside = (sidebar: HTMLElement, name: string) => within(sidebar).queryByRole('button', { name: `Open ${name} beside` })

  test('with no terminal on screen there is nothing to open beside', async () => {
    const sidebar = await twoAgents()
    expect(beside(sidebar, 'Claude Code in Weather_Station')).toBeNull()
  })

  test('another agent opens beside the one on screen, and both stay on screen', async () => {
    const sidebar = await twoAgents()
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    expect(beside(sidebar, 'Codex in Voxa')).toBeNull() // Not beside itself.

    fireEvent.click(beside(sidebar, 'Claude Code in Weather_Station')!)

    expect(visible('t1')).toBe(true)
    expect(visible('t2')).toBe(true)
    expect(screen.getByRole('region', { name: 'Claude Code · Weather_Station, beside' })).toBeDefined()
    expect(within(sidebar).getByRole('button', { name: 'Claude Code in Weather_Station' }).dataset.beside).toBe('true')
    expect(beside(sidebar, 'Claude Code in Weather_Station')).toBeNull() // Already there.
  })

  test('Close split leaves the first terminal alone on screen, still connected', async () => {
    const sidebar = await twoAgents()
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    fireEvent.click(beside(sidebar, 'Claude Code in Weather_Station')!)

    fireEvent.click(screen.getByRole('button', { name: 'Close split' }))

    expect(visible('t1')).toBe(true)
    expect(visible('t2')).toBe(false)
    expect(screen.getByTestId('terminal t2')).toBeDefined() // Still connected.
  })

  test('choosing the terminal beside makes it the main one; the other one moves beside it', async () => {
    const sidebar = await twoAgents()
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    fireEvent.click(beside(sidebar, 'Claude Code in Weather_Station')!)

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Claude Code in Weather_Station' }))

    expect(visible('t1')).toBe(true)
    expect(visible('t2')).toBe(true)
    expect(within(sidebar).getByRole('button', { name: 'Claude Code in Weather_Station' }).getAttribute('aria-current')).toBe('page')
    expect(screen.getByRole('region', { name: 'Codex · Voxa, beside' })).toBeDefined()
  })

  test('the overview closes the split', async () => {
    const sidebar = await twoAgents()
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    fireEvent.click(beside(sidebar, 'Claude Code in Weather_Station')!)

    fireEvent.click(within(sidebar).getByRole('button', { name: 'Overview' }))
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))

    expect(visible('t1')).toBe(true)
    expect(visible('t2')).toBe(false)
  })

  test('when the main agent ends, the one beside takes the whole width', async () => {
    const sidebar = await twoAgents()
    fireEvent.click(within(sidebar).getByRole('button', { name: 'Codex in Voxa' }))
    fireEvent.click(beside(sidebar, 'Claude Code in Weather_Station')!)

    fireEvent.click(screen.getByRole('button', { name: 'End t1' }))

    expect(visible('t2')).toBe(true)
    expect(screen.queryByRole('button', { name: 'Close split' })).toBeNull()
  })
})

test('Close split stays at hand while the pane beside shows its details (Codex review of #151)', () => {
  const terminals = [
    { id: 't1', agent: 'claudeCode' as const, projectDirectory: '/p/Weather_Station', startedAt: '2026-12-04T11:00:00Z', sessionId: 'w' },
    { id: 't2', agent: 'codex' as const, projectDirectory: '/p/Voxa', startedAt: '2026-12-04T11:00:00Z', sessionId: 'v' },
  ]
  const closed = vi.fn()
  render(<OverviewView overview={buildOverview(sessions, now)} now={now} sessions={sessions} status="live" terminals={terminals}
    opened={['t1', 't2']} selected="t1" beside="t2" onCloseBeside={closed} />)
  const pane = screen.getByRole('region', { name: 'Codex · Voxa, beside' })

  fireEvent.click(within(pane).getByRole('tab', { name: 'Details' }))
  fireEvent.click(within(pane).getByRole('button', { name: 'Close split' }))

  expect(closed).toHaveBeenCalledTimes(1)
  expect(within(pane).getAllByRole('button', { name: 'Close split' })).toHaveLength(1) // One, not one per tab.
  cleanup()
})

test("an agent that ends takes its terminal's own appearance with it (Simon, 2026-12-12)", async () => {
  localStorage.setItem('switchboard.appearance.terminals', JSON.stringify({ t1: { theme: 'neon', fontSize: 13, font: 'jetbrains-mono', cursor: 'block' } }))
  forgetAppearance() // As a reload does: earlier tests read the store before.
  vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
    { id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
  ]) }))
  window.history.pushState(null, '', '/')
  render(<Page />)
  const sidebar = await screen.findByRole('navigation', { name: 'Sessions' })
  fireEvent.click(await within(sidebar).findByRole('button', { name: 'Codex in Voxa' }))

  fireEvent.click(screen.getByRole('button', { name: 'End t1' }))

  expect(JSON.parse(localStorage.getItem('switchboard.appearance.terminals') ?? '{}')).toEqual({})
  cleanup()
  vi.unstubAllGlobals()
  localStorage.clear()
})

describe("a terminal's own appearance is dropped once its agent is gone (Codex review of #153)", () => {
  const OwnKey = 'switchboard.appearance.terminals'
  const look = { theme: 'neon', fontSize: 13, font: 'jetbrains-mono', cursor: 'block' }
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
    forgetAppearance()
  })

  test('even when its terminal was never opened on this page: the list of terminals says it ended', async () => {
    localStorage.setItem(OwnKey, JSON.stringify({ gone: look, t1: look }))
    forgetAppearance()
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([
      { id: 't1', agent: 'codex', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
    ]) }))
    window.history.pushState(null, '', '/')
    render(<Page />)

    await waitFor(() => expect(JSON.parse(localStorage.getItem(OwnKey) ?? '{}')).toEqual({ t1: look }))
  })

  test('but not when the list could not be read: nothing is forgotten on a failed request', async () => {
    localStorage.setItem(OwnKey, JSON.stringify({ t1: look }))
    forgetAppearance()
    vi.stubGlobal('EventSource', class { addEventListener() {} close() {} })
    const fetchMock = vi.fn().mockResolvedValueOnce({ ok: false, json: () => Promise.resolve([]) }).mockRejectedValue(new Error('offline'))
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')
    render(<Page />)

    await waitFor(() => expect(fetchMock).toHaveBeenCalled())
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(JSON.parse(localStorage.getItem(OwnKey) ?? '{}')).toEqual({ t1: look })
  })
})
