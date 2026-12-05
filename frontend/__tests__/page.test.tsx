import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react'
import Page from '../app/page'
import { OverviewView } from '../app/_overview/SessionOverview'
import { buildOverview } from '../app/_overview/overview'
import type { SessionSnapshot } from '../app/_overview/types'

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
    expect(screen.getByRole('region', { name: 'Needs you · 1' })).toBeDefined()
    expect(screen.getByText('fix/display-race')).toBeDefined()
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

    const needsYou = screen.getByRole('region', { name: 'Needs you · 1' })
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

  test('an expired start-up link says how to get in again', () => {
    render(<OverviewView overview={buildOverview([], now)} status="signed-out" />)

    expect(screen.getByText('This start-up link is no longer valid. Open the link Switchboard printed when it started.')).toBeDefined()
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
})
