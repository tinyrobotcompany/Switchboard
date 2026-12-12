'use client'

import { useEffect, useRef, useState } from 'react'

export type Matches = { resultIndex: number; resultCount: number } | null

/**
 * The find bar over a terminal (Simon, 2026-12-12): searches the scrollback as Simon types; Enter goes to the next
 * match, Shift+Enter to the previous one; Escape closes it and gives the keys back to the terminal.
 */
export default function FindBar({ matches, onFind, onClear, onClose }: {
  matches: Matches
  onFind: (term: string, direction: 'next' | 'previous', typing?: boolean) => void
  /** The field was emptied: no highlights, no count. */
  onClear: () => void
  onClose: () => void
}) {
  const [term, setTerm] = useState('')
  const field = useRef<HTMLInputElement>(null)
  useEffect(() => field.current?.focus(), [])

  const status = term === '' || matches === null ? ''
    : matches.resultCount === 0 ? 'No match'
      : matches.resultIndex < 0 ? `${matches.resultCount}+ matches` // Past the addon's limit, it stops counting.
        : `${matches.resultIndex + 1} of ${matches.resultCount}`
  const button = 'rounded px-1.5 py-0.5 text-muted hover:bg-raised hover:text-text disabled:opacity-40'

  return (
    <div role="search" className="absolute right-4 top-3 z-10 flex items-center gap-1.5 rounded-lg border border-line bg-surface px-2 py-1.5 text-[13px] shadow-xl">
      <input
        ref={field}
        type="text"
        role="searchbox" // Not type="search": the browser would add a second ✕ beside Close search.
        aria-label="Find in terminal"
        placeholder="Find"
        value={term}
        onChange={(event) => {
          setTerm(event.target.value)
          if (event.target.value !== '') onFind(event.target.value, 'next', true)
          else onClear()
        }}
        onKeyDown={(event) => {
          if (event.key === 'Escape') {
            event.preventDefault()
            onClose()
          } else if (event.key === 'Enter' && term !== '') {
            event.preventDefault()
            onFind(term, event.shiftKey ? 'previous' : 'next')
          }
        }}
        className="w-48 rounded border border-line bg-raised px-2 py-1 text-text outline-none focus:border-accent"
      />
      <span aria-live="polite" className="min-w-16 text-center tabular-nums text-muted">{status}</span>
      <button type="button" aria-label="Previous match" className={button} disabled={term === ''} onClick={() => onFind(term, 'previous')}>↑</button>
      <button type="button" aria-label="Next match" className={button} disabled={term === ''} onClick={() => onFind(term, 'next')}>↓</button>
      <button type="button" aria-label="Close search" className={button} onClick={onClose}>✕</button>
    </div>
  )
}
