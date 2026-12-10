import { useCallback, useEffect, useMemo, useState } from 'react'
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

function write(seen: Seen) {
  try {
    localStorage.setItem(StorageKey, JSON.stringify(seen))
  } catch {
    // Storage full or blocked: it is still remembered until the page reloads.
  }
}

/** The records of the sessions in `keep`, with `sessionId` seen up to `at` if given; `previous` itself if unchanged. */
function update(previous: Seen, keep: string[], sessionId?: string, at = 0): Seen {
  const next: Seen = {}
  for (const id of keep) if (previous[id] !== undefined) next[id] = previous[id]
  // Never back to an older time.
  if (sessionId !== undefined) next[sessionId] = Math.max(previous[sessionId] ?? 0, at)
  const same = Object.keys(next).length === Object.keys(previous).length && Object.entries(next).every(([id, time]) => previous[id] === time)
  return same ? previous : next
}

/**
 * When Simon last looked at each session, remembered across reloads, so a reply he has read leaves Your turn
 * (Simon, 2026-12-10). Only the sessions still running are kept, so the record never grows (Codex review of #129).
 * An empty `running` means not known yet (the terminals are still loading) or none runs: every record is kept then.
 */
export function useSeen(running: string[] = []): [Seen, (sessionId: string, at: number, keep: string[]) => void] {
  const [seen, setSeen] = useState<Seen>(() => (typeof window === 'undefined' ? {} : read()))
  const markSeen = useCallback((sessionId: string, at: number, keep: string[]) => {
    setSeen((previous) => {
      const next = update(previous, keep, sessionId, at)
      if (next !== previous) write(next)
      return next
    })
  }, [])
  const runningKey = running.join('\n')
  const kept = useMemo(() => (runningKey === '' ? seen : update(seen, runningKey.split('\n'))), [seen, runningKey])
  useEffect(() => {
    if (kept !== seen) write(kept)
  }, [kept, seen])
  return [kept, markSeen]
}
