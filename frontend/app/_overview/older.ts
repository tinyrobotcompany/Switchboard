// Sessions older than the server's start-up window, loaded on request (issue #72; docs/contracts/session-model.md).

/** How many older sessions are not loaded yet; 0 when it cannot be read. */
export async function olderRemaining(): Promise<number> {
  try {
    const response = await fetch('/api/sessions/older', { credentials: 'same-origin' })
    if (!response.ok) return 0
    const body = (await response.json()) as { remaining?: unknown }
    return typeof body.remaining === 'number' ? body.remaining : 0
  } catch {
    return 0
  }
}

/** Loads the next page; its sessions then arrive over the event stream. How many remain, or null when it failed. */
export async function loadOlderPage(): Promise<number | null> {
  try {
    const response = await fetch('/api/sessions/older', { method: 'POST', credentials: 'same-origin' })
    if (!response.ok) return null
    const body = (await response.json()) as { remaining?: unknown }
    return typeof body.remaining === 'number' ? body.remaining : null
  } catch {
    return null
  }
}
