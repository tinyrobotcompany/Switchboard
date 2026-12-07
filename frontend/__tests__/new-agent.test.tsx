import { afterEach, describe, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { OverviewView } from '../app/_overview/SessionOverview'
import { buildOverview } from '../app/_overview/overview'
import type { SessionSnapshot } from '../app/_overview/types'
import type { OwnedTerminal } from '../app/_overview/terminals'

const now = new Date('2026-12-06T12:00:00Z')
const session = {
  id: 's', kind: 'claudeCode', title: null, projectDirectory: '/Users/simon/Projects/Weather_Station', worktreePath: null,
  gitBranch: 'main', model: null, startedAt: null, lastActivityAt: '2026-12-06T11:59:00Z', currentTool: null, lastMessage: null,
  attention: null, needsAttention: false, agents: [],
  totalTokens: { input: 0, output: 0, cacheRead: 0, cacheCreation: 0, reasoning: 0, total: 0 },
} satisfies SessionSnapshot
const running: OwnedTerminal = { id: 'run 1', agent: 'codex', projectDirectory: '/Users/simon/Projects/Voxa', startedAt: '2026-12-06T08:00:00+00:00' }
const started: OwnedTerminal = { id: 'new-1', agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/Weather_Station', startedAt: '2026-12-06T12:00:00+00:00' }

function show(onTerminalsChanged = vi.fn(), status: 'live' | 'signed-out' = 'live', onOpen = vi.fn()) {
  render(<OverviewView overview={buildOverview([session], now)} status={status} terminals={[running]} onTerminalsChanged={onTerminalsChanged} onOpen={onOpen} />)
  return onTerminalsChanged
}

describe('starting an agent from the overview', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('the dialog offers recent projects and the two agents, Claude Code first', () => {
    show()

    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))

    const dialog = screen.getByRole('dialog', { name: 'New agent' })
    expect(within(dialog).getByRole('radio', { name: 'Claude Code' })).toHaveProperty('checked', true)
    expect(within(dialog).getByRole('radio', { name: 'Codex' })).toHaveProperty('checked', false)
    expect(within(dialog).getByRole('button', { name: '/Users/simon/Projects/Weather_Station' })).toBeDefined()
    expect(within(dialog).getByRole('button', { name: '/Users/simon/Projects/Voxa' })).toBeDefined()
    expect(within(dialog).getByRole('button', { name: 'Start' })).toHaveProperty('disabled', true)
  })

  test('starting shows the new terminal in the page and refreshes the list', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 201, json: () => Promise.resolve(started) })
    vi.stubGlobal('fetch', fetchMock)
    const opened = vi.fn()
    const changed = show(vi.fn(), 'live', opened)
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const dialog = screen.getByRole('dialog', { name: 'New agent' })

    fireEvent.click(within(dialog).getByRole('button', { name: '/Users/simon/Projects/Weather_Station' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/Weather_Station' })
    expect(opened).toHaveBeenCalledWith('new-1')
    expect(changed).not.toHaveBeenCalled() // The page refreshes the list when it opens the terminal.
  })

  test('a typed folder and Codex can be chosen', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 201, json: () => Promise.resolve(started) })
    vi.stubGlobal('fetch', fetchMock)
    show()
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const dialog = screen.getByRole('dialog', { name: 'New agent' })

    fireEvent.click(within(dialog).getByRole('radio', { name: 'Codex' }))
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Project folder' }), { target: { value: '  /Users/simon/Projects/New  ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(fetchMock).toHaveBeenCalledOnce())
    expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ agent: 'codex', projectDirectory: '/Users/simon/Projects/New' })
  })

  test('a refused start keeps the dialog open with the reason', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 400, json: () => Promise.resolve({ error: 'Choose an existing folder inside your home folder.' }) }))
    const changed = show()
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const dialog = screen.getByRole('dialog', { name: 'New agent' })

    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Project folder' }), { target: { value: '/etc' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(within(dialog).getByRole('alert').textContent).toBe('Choose an existing folder inside your home folder.'))
    expect(changed).not.toHaveBeenCalled()
    expect(within(dialog).getByRole('button', { name: 'Start' })).toHaveProperty('disabled', false)
  })

  test('once started, the dialog cannot be cancelled, since the start goes on', async () => {
    let answer: (value: unknown) => void = () => {}
    vi.stubGlobal('fetch', vi.fn(() => new Promise((resolve) => { answer = resolve })))
    show()
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const dialog = screen.getByRole('dialog', { name: 'New agent' })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Project folder' }), { target: { value: '/etc' } })

    fireEvent.click(within(dialog).getByRole('button', { name: 'Start' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    expect(within(dialog).getByRole('button', { name: 'Cancel' })).toHaveProperty('disabled', true)
    expect(screen.getByRole('dialog', { name: 'New agent' })).toBeDefined()
    expect(within(dialog).getByText('Starting…')).toBeDefined()
    answer({ ok: false, status: 400, json: () => Promise.resolve({ error: 'Choose an existing folder inside your home folder.' }) })
    await waitFor(() => expect(within(dialog).getByRole('alert')).toBeDefined())
    expect(within(dialog).getByRole('button', { name: 'Cancel' })).toHaveProperty('disabled', false)
  })

  test('cancel closes the dialog without starting anything', () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    show()
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))

    fireEvent.click(within(screen.getByRole('dialog', { name: 'New agent' })).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  test('a signed-out page offers no new agent', () => {
    show(vi.fn(), 'signed-out')

    expect(screen.queryByRole('button', { name: 'New agent' })).toBeNull()
  })
})

describe('ending an agent from the overview', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('ending asks first, and only ends the agent once confirmed', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)
    const changed = show()
    const row = within(screen.getByRole('region', { name: 'Terminals · 1' })).getByRole('listitem')

    fireEvent.click(within(row).getByRole('button', { name: 'End agent' }))
    expect(within(row).getByText('End this agent? Its terminal closes; the conversation stays in its logs, so you can continue it later.')).toBeDefined()
    expect(fetchMock).not.toHaveBeenCalled()

    fireEvent.click(within(row).getByRole('button', { name: 'Yes, end it' }))

    await waitFor(() => expect(changed).toHaveBeenCalledOnce())
    expect(fetchMock).toHaveBeenCalledWith('/api/terminals/run%201', { method: 'DELETE', credentials: 'same-origin' })
  })

  test('while ending, the confirmation cannot be sent twice', async () => {
    let answer: (value: unknown) => void = () => {}
    const fetchMock = vi.fn(() => new Promise((resolve) => { answer = resolve }))
    vi.stubGlobal('fetch', fetchMock)
    const changed = show()
    const row = within(screen.getByRole('region', { name: 'Terminals · 1' })).getByRole('listitem')

    fireEvent.click(within(row).getByRole('button', { name: 'End agent' }))
    fireEvent.click(within(row).getByRole('button', { name: 'Yes, end it' }))
    fireEvent.click(within(row).getByRole('button', { name: 'Yes, end it' }))

    expect(within(row).getByRole('button', { name: 'Yes, end it' })).toHaveProperty('disabled', true)
    expect(fetchMock).toHaveBeenCalledOnce()
    answer({ ok: true, status: 204 })
    await waitFor(() => expect(changed).toHaveBeenCalledOnce())
  })

  test('cancelling the question ends nothing', () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    show()
    const row = within(screen.getByRole('region', { name: 'Terminals · 1' })).getByRole('listitem')

    fireEvent.click(within(row).getByRole('button', { name: 'End agent' }))
    fireEvent.click(within(row).getByRole('button', { name: 'Cancel' }))

    expect(within(row).queryByText('End this agent? Its terminal closes; the conversation stays in its logs, so you can continue it later.')).toBeNull()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  test('a failed end says why', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 500, json: () => Promise.resolve({ error: 'The agent could not be stopped: tmux did not answer within 10 s.' }) }))
    const changed = show()
    const row = within(screen.getByRole('region', { name: 'Terminals · 1' })).getByRole('listitem')

    fireEvent.click(within(row).getByRole('button', { name: 'End agent' }))
    fireEvent.click(within(row).getByRole('button', { name: 'Yes, end it' }))

    await waitFor(() => expect(within(row).getByRole('alert').textContent).toBe('The agent could not be stopped: tmux did not answer within 10 s.'))
    expect(changed).not.toHaveBeenCalled()
  })
})
