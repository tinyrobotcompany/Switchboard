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

// Simon, 2026-12-11: after Switchboard restarts (an update, say), a tab left open is signed out, as each start makes a
// new session secret. It kept showing "Reconnecting…" and every request quietly failed, so Tab completion did nothing.
describe("connect, when Switchboard has restarted", () => {
  function stream() {
    const source = { addEventListener: vi.fn(), close: vi.fn(), onopen: null as null | (() => void), onerror: null as null | (() => void) }
    const onStatus = vi.fn()
    connect(vi.fn(function () { return source }) as unknown as typeof EventSource, vi.fn(), onStatus)
    return { source, onStatus }
  }

  afterEach(() => vi.unstubAllGlobals())

  test("a lost connection whose session is refused says so and stops reconnecting", async () => {
    const fetchMock = vi.fn().mockResolvedValue({ status: 401 })
    vi.stubGlobal("fetch", fetchMock)
    const { source, onStatus } = stream()

    source.onerror?.()

    await vi.waitFor(() => expect(onStatus).toHaveBeenLastCalledWith("restarted"))
    expect(onStatus.mock.calls).toEqual([["reconnecting"], ["restarted"]])
    expect(source.close).toHaveBeenCalled()
    expect(fetchMock).toHaveBeenCalledWith("/api/session", expect.objectContaining({ credentials: "same-origin", cache: "no-store" }))
  })

  test("while the session is still valid, or the server is not answering yet, it keeps reconnecting", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce({ status: 204 }).mockRejectedValueOnce(new TypeError("down")))
    const { source, onStatus } = stream()

    source.onerror?.()
    source.onerror?.()
    await new Promise((resolve) => setTimeout(resolve, 10))

    expect(onStatus.mock.calls).toEqual([["reconnecting"], ["reconnecting"]])
    expect(source.close).not.toHaveBeenCalled()
  })

  test("a session check that answers after the page closed the stream changes nothing (Codex review of #138)", async () => {
    let answer: (status: number) => void = () => {}
    vi.stubGlobal("fetch", vi.fn(() => new Promise((resolve) => { answer = (status) => resolve({ status }) })))
    const source = { addEventListener: vi.fn(), close: vi.fn(), onopen: null as null | (() => void), onerror: null as null | (() => void) }
    const onStatus = vi.fn()
    const close = connect(vi.fn(function () { return source }) as unknown as typeof EventSource, vi.fn(), onStatus)

    source.onerror?.()
    close()
    answer(401)
    await new Promise((resolve) => setTimeout(resolve, 10))

    expect(onStatus.mock.calls).toEqual([["reconnecting"]])
    expect(source.close).toHaveBeenCalledTimes(1)
  })

  test("a session check that never answers gives up after two seconds, so the next drop is checked again (Codex review of #138)", async () => {
    vi.useFakeTimers()
    try {
      const fetchMock = vi.fn()
        .mockImplementationOnce((_url: string, init?: RequestInit) => new Promise((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")))
        }))
        .mockResolvedValueOnce({ status: 401 })
      vi.stubGlobal("fetch", fetchMock)
      const { source, onStatus } = stream()

      source.onerror?.()
      await vi.advanceTimersByTimeAsync(2000)
      source.onerror?.()
      await vi.advanceTimersByTimeAsync(0)

      expect(fetchMock).toHaveBeenCalledTimes(2)
      expect(onStatus).toHaveBeenLastCalledWith("restarted")
    } finally {
      vi.useRealTimers()
    }
  })
})
