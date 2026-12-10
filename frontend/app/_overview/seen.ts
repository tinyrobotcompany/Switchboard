import { useCallback, useState } from 'react'
import type { Seen } from './overview'

/** Kept in this browser only: which replies Simon has looked at is nobody else's business, and needs no server. */
const StorageKey = 'switchboard.seen'

function read(): Seen {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(StorageKey) ?? '{}')
    return value && typeof value === 'object' ? (value as Seen) : {}
  } catch {
    return {} // Unreadable or blocked storage: every reply simply counts as new.
  }
}

/**
 * When Simon last looked at each session, remembered across reloads, so a reply he has read leaves Your turn
 * (Simon, 2026-12-10). Only the sessions still in `keep` are stored, so the record never grows.
 */
export function useSeen(): [Seen, (sessionId: string, at: number, keep: string[]) => void] {
  const [seen, setSeen] = useState<Seen>(() => (typeof window === 'undefined' ? {} : read()))
  const markSeen = useCallback((sessionId: string, at: number, keep: string[]) => {
    setSeen((previous) => {
      if ((previous[sessionId] ?? 0) >= at) return previous
      const next: Seen = { [sessionId]: at }
      for (const id of keep) if (id !== sessionId && previous[id] !== undefined) next[id] = previous[id]
      try {
        localStorage.setItem(StorageKey, JSON.stringify(next))
      } catch {
        // Storage full or blocked: it is still remembered until the page reloads.
      }
      return next
    })
  }, [])
  return [seen, markSeen]
}
