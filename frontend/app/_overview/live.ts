import type { SessionSnapshot } from './types'

// The browser side of ADR-0004 §3 (token for cookie) and of the session stream (docs/contracts/session-model.md).

export type Sessions = ReadonlyMap<string, SessionSnapshot>
export type StreamStatus = 'connecting' | 'live' | 'reconnecting' | 'restarted'

/** Applies one stream message: a snapshot replaces every session, a session event replaces that one. */
export function applyMessage(sessions: Sessions, type: 'snapshot' | 'session', data: string): Sessions {
  if (type === 'snapshot') {
    return new Map((JSON.parse(data) as SessionSnapshot[]).map((s) => [s.id, s]))
  }

  const session = JSON.parse(data) as SessionSnapshot
  return new Map(sessions).set(session.id, session)
}

/**
 * Exchanges the start-up token in the link (`#token=…`) for the session cookie, once, and removes it from
 * the address bar whatever the answer, so it is not kept in history or shown on screen.
 */
export async function signIn(window: Window): Promise<'signed-in' | 'refused' | 'unreachable' | 'no-token' | 'cookie-blocked'> {
  const token = new URLSearchParams(window.location.hash.slice(1)).get('token')
  if (!token) return 'no-token'

  window.history.replaceState(null, '', window.location.pathname + window.location.search)
  try {
    const response = await fetch('/api/session', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ token }),
      credentials: 'same-origin',
    })
    if (response.ok) return (await cookieKept()) ? 'signed-in' : 'cookie-blocked'
    // Only an authentication answer means the link is invalid; any other error is the server's.
    return response.status === 401 || response.status === 403 ? 'refused' : 'unreachable'
  } catch {
    return 'unreachable' // The server is not answering; the page says how to try again.
  }
}

/**
 * Whether the browser kept the session cookie. Safari drops a Secure cookie on http://127.0.0.1, so it signs in and then
 * has no session (Simon's Homebrew test of 2026-12-09). Only a refusal counts: a failed check does not block the page.
 */
async function cookieKept(): Promise<boolean> {
  try {
    const response = await fetch('/api/session', { credentials: 'same-origin', cache: 'no-store' })
    return response.status !== 401 && response.status !== 403
  } catch {
    return true
  }
}

/**
 * Opens the stream. EventSource reconnects by itself and resumes with Last-Event-ID. Returns a close function.
 * Each start of Switchboard makes a new session secret, so a tab left open across a restart (an update, say) is signed
 * out and would reconnect for ever while every request fails (Simon, 2026-12-11). When the stream drops, the page asks
 * whether its session still counts; if refused, it stops and reports 'restarted'.
 */
export function connect(
  EventSourceType: typeof EventSource,
  onMessage: (type: 'snapshot' | 'session', data: string) => void,
  onStatus: (status: StreamStatus) => void,
): () => void {
  const source = new EventSourceType('/api/events')
  source.addEventListener('snapshot', (event) => onMessage('snapshot', (event as MessageEvent<string>).data))
  source.addEventListener('session', (event) => onMessage('session', (event as MessageEvent<string>).data))
  source.onopen = () => onStatus('live')
  let checking = false
  let closed = false
  source.onerror = () => {
    onStatus('reconnecting')
    if (checking) return
    checking = true
    sessionRefused().then((refused) => {
      checking = false
      // Closed by the page meanwhile: a late answer changes nothing (Codex review of #138).
      if (!refused || closed) return
      source.close()
      onStatus('restarted')
    })
  }
  return () => {
    closed = true
    source.close()
  }
}

/** Whether Switchboard refuses this tab's session cookie. A server not answering yet is not a refusal. */
async function sessionRefused(): Promise<boolean> {
  // A check that hangs gives up, so the next drop is checked again (Codex review of #138).
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), SessionCheckTimeoutMs)
  try {
    const response = await fetch('/api/session', { credentials: 'same-origin', cache: 'no-store', signal: controller.signal })
    return response.status === 401 || response.status === 403
  } catch {
    return false
  } finally {
    clearTimeout(timeout)
  }
}

const SessionCheckTimeoutMs = 2000
