import { afterEach, describe, expect, test, vi } from 'vitest'
import { applyMessage, connect, signIn } from '../app/_overview/live'
import type { SessionSnapshot } from '../app/_overview/types'

const s = (id: string, title: string) => ({ id, title }) as SessionSnapshot

describe('applyMessage', () => {
  test('a snapshot replaces every session', () => {
    const before = new Map([['old', s('old', 'Old')]])

    const after = applyMessage(before, 'snapshot', JSON.stringify([s('a', 'A'), s('b', 'B')]))

    expect([...after.keys()]).toEqual(['a', 'b'])
  })

  test('a session event replaces or adds that one session and keeps the others', () => {
    const before = new Map([['a', s('a', 'A')], ['b', s('b', 'B')]])

    const after = applyMessage(applyMessage(before, 'session', JSON.stringify(s('a', 'A2'))), 'session', JSON.stringify(s('c', 'C')))

    expect([...after.values()].map((x) => x.title)).toEqual(['A2', 'B', 'C'])
    expect(before.get('a')?.title).toBe('A') // The previous state is not changed in place.
  })
})

describe('signIn', () => {
  afterEach(() => vi.unstubAllGlobals())

  test('exchanges the token from the start-up link once, then removes it from the address bar', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)
    const replaceState = vi.spyOn(window.history, 'replaceState')
    window.history.pushState(null, '', '/#token=abc_DEF-123')

    await expect(signIn(window)).resolves.toBe('signed-in')

    expect(fetchMock).toHaveBeenCalledWith('/api/session', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ token: 'abc_DEF-123' }),
      credentials: 'same-origin',
    })
    // Then checks the browser kept the cookie.
    expect(fetchMock).toHaveBeenLastCalledWith('/api/session', { credentials: 'same-origin', cache: 'no-store' })
    expect(replaceState).toHaveBeenCalledWith(null, '', '/')
    expect(window.location.hash).toBe('')
  })

  test('a browser that drops the sign-in cookie is reported, not taken for a valid sign-in', async () => {
    // Safari refuses the Secure cookie on http://127.0.0.1 (Simon's Homebrew test of 2026-12-09).
    vi.stubGlobal('fetch', vi.fn()
      .mockResolvedValueOnce({ ok: true, status: 204 })
      .mockResolvedValueOnce({ ok: false, status: 401 }))
    window.history.pushState(null, '', '/#token=abc')

    await expect(signIn(window)).resolves.toBe('cookie-blocked')
  })

  test('a failed check after a good exchange does not block the page', async () => {
    vi.stubGlobal('fetch', vi.fn()
      .mockResolvedValueOnce({ ok: true, status: 204 })
      .mockRejectedValueOnce(new TypeError('Failed to fetch')))
    window.history.pushState(null, '', '/#token=abc')

    await expect(signIn(window)).resolves.toBe('signed-in')
  })

  test('a refused token is reported and still removed from the address bar', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401 }))
    window.history.pushState(null, '', '/#token=stale')

    await expect(signIn(window)).resolves.toBe('refused')
    expect(window.location.hash).toBe('')
  })

  test('a server error during the exchange is not taken for an expired link', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 503 }))
    window.history.pushState(null, '', '/#token=abc')

    await expect(signIn(window)).resolves.toBe('unreachable')
  })

  test('a network failure during the exchange is reported, and the token is still removed', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')))
    window.history.pushState(null, '', '/#token=abc')

    await expect(signIn(window)).resolves.toBe('unreachable')
    expect(window.location.hash).toBe('')
  })

  test('without a token there is nothing to exchange (the cookie may still be valid)', async () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    window.history.pushState(null, '', '/')

    await expect(signIn(window)).resolves.toBe('no-token')
    expect(fetchMock).not.toHaveBeenCalled()
  })
})

describe('connect', () => {
  test('opens /api/events and passes snapshot and session messages on, and reports the connection state', () => {
    const listeners = new Map<string, (event: MessageEvent) => void>()
    const source = {
      addEventListener: vi.fn((type: string, listener: (event: MessageEvent) => void) => listeners.set(type, listener)),
      close: vi.fn(),
      onopen: null as null | (() => void),
      onerror: null as null | (() => void),
    }
    const EventSourceMock = vi.fn(function () { return source })
    const onMessage = vi.fn()
    const onStatus = vi.fn()

    const close = connect(EventSourceMock as unknown as typeof EventSource, onMessage, onStatus)
    listeners.get('snapshot')?.(new MessageEvent('snapshot', { data: '[]' }))
    listeners.get('session')?.(new MessageEvent('session', { data: '{"id":"a"}' }))
    source.onopen?.()
    source.onerror?.()
    close()

    expect(EventSourceMock).toHaveBeenCalledWith('/api/events')
    expect(onMessage.mock.calls).toEqual([['snapshot', '[]'], ['session', '{"id":"a"}']])
    expect(onStatus.mock.calls).toEqual([['live'], ['reconnecting']])
    expect(source.close).toHaveBeenCalled()
  })
})
