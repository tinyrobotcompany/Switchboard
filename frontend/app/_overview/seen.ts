import { useCallback, useEffect, useState } from 'react'
import type { Seen } from './overview'

/** Kept in this browser only: which replies Simon has looked at is nobody else's business, and needs no server. */
const StorageKey = 'switchboard.seen'

function read(): Seen {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(StorageKey) ?? '{}')
    if (!value || typeof value !== 'object' || Array.isArray(value)) return {}
    // Only a plausible time is trusted: a wrong one could hide a new reply under Quiet (Codex review of #129).
    const latest = Date.now() + 60_000
    return Object.fromEntries(Object.entries(value).filter((entry): entry is [string, number] => {
      const time = entry[1]
      return typeof time === 'number' && Number.isFinite(time) && time >= 0 && time <= latest
    }))
  } catch {
    return {} // Unreadable or blocked storage: every reply simply counts as new.
  }
}

/** Only the records of the sessions in `keep`; `seen` itself if nothing is dropped. */
function keepOnly(seen: Seen, keep: string[]): Seen {
  const kept = Object.fromEntries(Object.entries(seen).filter(([id]) => keep.includes(id)))
  return Object.keys(kept).length === Object.keys(seen).length ? seen : kept
}

/**
 * When Simon last looked at each session, remembered across reloads, so a reply he has read leaves Your turn
 * (Simon, 2026-12-10). The records of sessions no longer `running` are dropped when the running sessions change, so
 * the record never grows (Codex review of #129). An empty `running` means not known yet (the terminals are still
 * loading) or none runs: nothing is dropped then.
 */
export function useSeen(running: string[]): [Seen, (sessionId: string, at: number) => void] {
  const [seen, setSeen] = useState<Seen>(() => (typeof window === 'undefined' ? {} : read()))
  // Following the running sessions during render, as React advises for state that follows a prop.
  const runningKey = running.filter(Boolean).join('\n')
  const [prunedFor, setPrunedFor] = useState('')
  if (runningKey !== '' && runningKey !== prunedFor) {
    setPrunedFor(runningKey)
    setSeen((previous) => keepOnly(previous, runningKey.split('\n')))
  }

  const markSeen = useCallback((sessionId: string, at: number) => {
    // Never back to an older time.
    setSeen((previous) => ((previous[sessionId] ?? 0) >= at ? previous : { ...previous, [sessionId]: at }))
  }, [])

  useEffect(() => {
    try {
      localStorage.setItem(StorageKey, JSON.stringify(seen))
    } catch {
      // Storage full or blocked: it is still remembered until the page reloads.
    }
  }, [seen])
  return [seen, markSeen]
}
