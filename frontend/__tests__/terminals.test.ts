import { afterEach, describe, expect, test, vi } from 'vitest'
import { loadTerminals, startTerminal, stopTerminal, type OwnedTerminal } from '../app/_overview/terminals'

const listed: OwnedTerminal[] = [
  { id: 'a', agent: 'claudeCode', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00' },
]

describe('loadTerminals', () => {
  afterEach(() => vi.unstubAllGlobals())

  test('reads the terminals Switchboard started, with the session cookie', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve(listed) })
    vi.stubGlobal('fetch', fetchMock)

    await expect(loadTerminals()).resolves.toEqual(listed)
    expect(fetchMock).toHaveBeenCalledWith('/api/terminals', { credentials: 'same-origin' })
  })

  test('a refused or failed request lists none', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401 }))
    await expect(loadTerminals()).resolves.toEqual([])

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('offline')))
    await expect(loadTerminals()).resolves.toEqual([])
  })
})

describe('startTerminal', () => {
  afterEach(() => vi.unstubAllGlobals())

  test('asks Switchboard to start the agent in the folder and answers with its terminal', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 201, json: () => Promise.resolve(listed[0]) })
    vi.stubGlobal('fetch', fetchMock)

    await expect(startTerminal('codex', '/p/Voxa')).resolves.toEqual({ terminal: listed[0] })
    expect(fetchMock).toHaveBeenCalledWith('/api/terminals', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ agent: 'codex', projectDirectory: '/p/Voxa' }),
      credentials: 'same-origin',
    })
  })

  test('a refusal answers with the reason Switchboard gave', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 400, json: () => Promise.resolve({ error: 'Choose an existing folder inside your home folder.' }) }))

    await expect(startTerminal('codex', '/etc')).resolves.toEqual({ error: 'Choose an existing folder inside your home folder.' })
  })

  test('an answer without a reason, or no answer, still says what failed', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401, json: () => Promise.reject(new SyntaxError('empty')) }))
    await expect(startTerminal('codex', '/p/Voxa')).resolves.toEqual({ error: 'Switchboard no longer accepts this page. Reload it, then try again.' })

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('offline')))
    await expect(startTerminal('codex', '/p/Voxa')).resolves.toEqual({ error: 'Could not reach Switchboard.' })
  })
})

describe('stopTerminal', () => {
  afterEach(() => vi.unstubAllGlobals())

  test('asks Switchboard to stop the terminal', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await expect(stopTerminal('a b')).resolves.toBeNull()
    expect(fetchMock).toHaveBeenCalledWith('/api/terminals/a%20b', { method: 'DELETE', credentials: 'same-origin' })
  })

  test('a terminal that is already gone counts as stopped', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404 }))

    await expect(stopTerminal('a')).resolves.toBeNull()
  })

  test('a failure answers with the reason', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 500, json: () => Promise.resolve({ error: 'The agent could not be stopped: tmux did not answer within 10 s.' }) }))
    await expect(stopTerminal('a')).resolves.toBe('The agent could not be stopped: tmux did not answer within 10 s.')

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('offline')))
    await expect(stopTerminal('a')).resolves.toBe('Could not reach Switchboard.')
  })
})
