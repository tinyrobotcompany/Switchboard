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
      // Never back to an older time; sessions no longer running are dropped either way (Codex review of #129).
      const next: Seen = { [sessionId]: Math.max(previous[sessionId] ?? 0, at) }
      for (const id of keep) if (id !== sessionId && previous[id] !== undefined) next[id] = previous[id]
      const same = Object.keys(next).length === Object.keys(previous).length
        && Object.entries(next).every(([id, time]) => previous[id] === time)
      if (same) return previous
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
