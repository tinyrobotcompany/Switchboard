import { afterEach, describe, expect, test, vi } from 'vitest'
import { loadTerminals, type OwnedTerminal } from '../app/_overview/terminals'

const listed: OwnedTerminal[] = [
  { id: 'a', agent: 'claudeCode', projectDirectory: '/p/Voxa', startedAt: '2026-12-06T08:00:00+00:00', exited: false },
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
