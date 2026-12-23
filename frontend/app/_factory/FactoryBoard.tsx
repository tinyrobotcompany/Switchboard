'use client'

import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'

// The Factory tab (docs/rules/FB-factory-board.md): pick a repository Switchboard knows, see its open GitHub issues as
// work. The server works out every status, reason and message (one source); this page only shows them, as text.

type Status = 'ready' | 'inProgress' | 'needsDecision' | 'blocked' | 'notReady'

interface Item {
  number: number
  title: string
  priority: string | null
  status: Status
  reason: string
  parent: { number: number; title: string | null } | null
}

interface Board {
  repository: string
  readAt: string
  truncated: boolean
  counts: Record<Status, number>
  items: Item[]
}

interface Known { repository: string; uses: string }

type Read = { kind: 'idle' } | { kind: 'reading' } | { kind: 'board'; board: Board } | { kind: 'failed'; message: string }

const Remembered = 'switchboard.factory.repository'
const Unreadable = "GitHub's answer could not be read. Try again."

// FB4: the groups, in their order, with their headings; FB3: the same order for the counts.
const Groups: { status: Status; heading: string; counted: string }[] = [
  { status: 'ready', heading: 'Ready', counted: 'ready' },
  { status: 'inProgress', heading: 'In progress', counted: 'in progress' },
  { status: 'needsDecision', heading: 'Needs your decision', counted: 'needs your decision' },
  { status: 'blocked', heading: 'Blocked', counted: 'blocked' },
  { status: 'notReady', heading: 'Not ready', counted: 'not ready' },
]

const readTime = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })

function remembered(): string | null {
  try {
    return localStorage.getItem(Remembered)
  } catch {
    return null
  }
}

function remember(repository: string) {
  try {
    localStorage.setItem(Remembered, repository)
  } catch {
    // Private mode: nothing is remembered.
  }
}

/** A failed read of the list: a list of repositories already shown stays (FB2); with none, it says so (FB29). */
const keepShown = (shown: Known[] | 'failed' | null): Known[] | 'failed' => (Array.isArray(shown) && shown.length > 0 ? shown : 'failed')

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null

/** FB34: an answer is a board only when every field the page shows has the type it is shown as (see Board, Item). */
const isText = (value: unknown): value is string => typeof value === 'string'
const isTextOrNone = (value: unknown) => value === null || value === undefined || isText(value)

const Statuses = new Set<unknown>(['ready', 'inProgress', 'needsDecision', 'blocked', 'notReady'])
const RepositoryName = /^[A-Za-z0-9][A-Za-z0-9-]{0,38}\/(?!\.{1,2}$)[A-Za-z0-9_.][A-Za-z0-9_.-]{0,99}$/ // FB19, as the server checks it

const isIssueNumber = (value: unknown) => Number.isInteger(value) && (value as number) > 0

function isItem(item: unknown): item is Item {
  return isObject(item) && isIssueNumber(item.number) && isText(item.title)
    && isTextOrNone(item.priority) && Statuses.has(item.status) && isText(item.reason)
    && (item.parent === null || item.parent === undefined
      || (isObject(item.parent) && isIssueNumber(item.parent.number) && isTextOrNone(item.parent.title)))
}

function isBoard(body: unknown): body is Board {
  return isObject(body) && isText(body.repository) && RepositoryName.test(body.repository) && isText(body.readAt) && !Number.isNaN(Date.parse(body.readAt))
    && (body.truncated === undefined || typeof body.truncated === 'boolean')
    && isObject(body.counts) && Groups.every((group) => Number.isFinite((body.counts as Record<string, unknown>)[group.status]))
    && Array.isArray(body.items) && body.items.every(isItem)
}

/** FB34: an entry of the repository list the page cannot show is left out. */
const isKnown = (entry: unknown): entry is Known =>
  isObject(entry) && typeof entry.repository === 'string' && typeof entry.uses === 'string'

/**
 * The Factory tab's content. Nothing is read before sign-in or while the tab is hidden (FB2). Signed out, the board
 * is unmounted, so what it showed is forgotten and signing in again starts afresh (FB33).
 */
export function FactoryBoard({ signedIn, shown }: { signedIn: boolean; shown: boolean }) {
  if (!signedIn) return <p className="mx-auto max-w-5xl px-6 py-6 text-muted">Sign in to Switchboard to see the factory board.</p>
  return <SignedInBoard shown={shown} />
}

function SignedInBoard({ shown }: { shown: boolean }) {
  const [known, setKnown] = useState<Known[] | 'failed' | null>(null)
  const [listAsked, setListAsked] = useState(0)
  const [chosen, setChosen] = useState<string | null>(null)
  const [read, setRead] = useState<Read>({ kind: 'idle' })
  const [otherOpen, setOtherOpen] = useState(false)
  const [other, setOther] = useState('')
  const reading = useRef(false)
  const mounted = useRef(true) // FB33: a read that ends after sign-out changes nothing
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  const started = useRef(false) // the remembered repository is read once, on the first show
  // A name refused from the field leaves the screen as it was (FB29): what was shown before each read.
  const [fieldError, setFieldError] = useState<string | null>(null)
  const shownBefore = useRef<{ chosen: string | null; read: Read }>({ chosen: null, read: { kind: 'idle' } })
  useEffect(() => { if (read.kind !== 'reading') shownBefore.current = { chosen, read } }, [chosen, read])
  const field = useRef<HTMLInputElement>(null)
  const otherButton = useRef<HTMLButtonElement>(null) // FB32: Read them again hands focus here before it goes away
  const messageId = useId()

  const show = useCallback(async (repository: string, fromField = false) => {
    if (reading.current) return // FB7: one read at a time
    reading.current = true
    started.current = true
    const before = { chosen: shownBefore.current.chosen, read: shownBefore.current.read }
    setChosen(repository)
    setRead({ kind: 'reading' })
    try {
      const response = await fetch('/api/factory/board', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ repo: repository }),
      })
      const body = await response.json().catch(() => null)
      if (!mounted.current) return
      // FB34: a 200 that is not a board is Unreadable, whatever text it carries; only a refusal brings its own message.
      const message = !response.ok && typeof body?.message === 'string' ? body.message : Unreadable
      if (response.ok && isBoard(body)) {
        remember(repository)
        setFieldError(null)
        setRead({ kind: 'board', board: body })
      } else if (fromField && response.status === 400) {
        setChosen(before.chosen)
        setRead(before.read)
        setFieldError(message)
      } else {
        setFieldError(null)
        setRead({ kind: 'failed', message })
      }
    } catch {
      if (!mounted.current) return
      setFieldError(null)
      setRead({ kind: 'failed', message: Unreadable })
    } finally {
      reading.current = false
    }
  }, [])

  // Each time the tab opens: the known repositories. The first time only: the one shown last, read again (FB2);
  // later, what is on screen stays.
  useEffect(() => {
    if (!shown) return
    let current = true
    void (async () => {
      try {
        const response = await fetch('/api/factory/repositories')
        const body = response.ok ? await response.json() : null
        if (!current) return
        if (!Array.isArray(body?.repositories)) {
          setKnown(keepShown) // FB29: never "No repository yet"; FB2: a list on screen stays
          return
        }
        const repositories: Known[] = body.repositories.filter(isKnown)
        setKnown(repositories)
        if (repositories.length === 0) setOtherOpen(true) // FB28
      } catch {
        if (current) setKnown(keepShown)
      }
    })()
    void (async () => {
      await null // after the effect, so the read's own state changes happen outside it
      const last = remembered()
      if (current && last && !started.current) {
        started.current = true
        await show(last)
      }
    })()
    return () => { current = false }
  }, [shown, show, listAsked])

  const busy = read.kind === 'reading'
  const openOther = () => setOtherOpen(true)
  useEffect(() => { if (otherOpen) field.current?.focus() }, [otherOpen]) // the field takes focus when it opens
  const showOther = () => { if (other.trim() !== '') void show(other.trim(), true) }
  const onKey = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Enter') {
      event.preventDefault()
      showOther()
    }
  }
  const refused = fieldError !== null

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-6 py-6">
      <section aria-labelledby="factory-repositories" className="flex flex-col gap-3">
        <h2 id="factory-repositories" className="m-0 text-lg font-semibold">Repositories</h2>
        {known === 'failed' && (
          <div className="flex flex-wrap items-center gap-3">
            <p className="m-0 text-[13px] text-attn">Switchboard could not read its repositories.</p>
            <button type="button" onClick={() => { (otherButton.current ?? field.current)?.focus(); setListAsked((count) => count + 1) }}
              className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Read them again</button>
          </div>
        )}
        {Array.isArray(known) && known.length === 0 && (
          <p className="m-0 text-[13px] text-muted">No repository yet: start a plan or an agent in one, or choose Other repository…</p>
        )}
        <div className="flex flex-wrap gap-2">
          {(Array.isArray(known) ? known : []).map((repository) => (
            <button key={repository.repository} type="button" aria-disabled={busy} onClick={() => void show(repository.repository)}
              aria-pressed={chosen === repository.repository}
              className={`flex flex-col items-start rounded-lg border px-3 py-2 text-left aria-disabled:opacity-60 ${
                chosen === repository.repository ? 'border-accent bg-raised' : 'border-line'}`}>
              <span className="font-mono text-[13px] font-semibold text-text">{repository.repository}</span>
              <span className="text-xs text-muted"> {repository.uses}</span>
            </button>
          ))}
          {!otherOpen && (
            <button ref={otherButton} type="button" onClick={openOther} className="rounded-lg border border-dashed border-line px-3 py-2 text-[13px] text-text">
              Other repository…
            </button>
          )}
        </div>
        {otherOpen && (
          <div className="flex flex-col gap-1">
            <div className="flex flex-wrap items-center gap-2">
              <label htmlFor="factory-other" className="text-[13px] text-muted">Repository</label>
              <input id="factory-other" ref={field} type="text" value={other} placeholder="owner/name" spellCheck={false} autoComplete="off"
                onChange={(event) => setOther(event.target.value)} onKeyDown={onKey}
                aria-invalid={refused ? 'true' : undefined} aria-describedby={refused ? messageId : undefined}
                className="w-72 rounded-lg border border-line bg-surface px-3 py-1.5 font-mono text-[13px] text-text" />
              <button type="button" aria-disabled={busy} onClick={showOther}
                className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg aria-disabled:opacity-60">
                Show issues
              </button>
            </div>
            {refused && <p id={messageId} className="m-0 text-[13px] text-attn">{fieldError}</p>}
          </div>
        )}
      </section>

      <BoardPart read={read} chosen={chosen} busy={busy} onRefresh={() => chosen && void show(chosen)} />
    </div>
  )
}

function BoardPart({ read, chosen, busy, onRefresh }: { read: Read; chosen: string | null; busy: boolean; onRefresh: () => void }) {
  const refresh = useRef<HTMLButtonElement>(null) // FB32: Try again hands focus here before it goes away
  if (chosen === null) return <p className="m-0 text-muted">Choose a repository to see its open issues</p>
  const board = read.kind === 'board' ? read.board : null
  return (
    <section aria-labelledby="factory-board" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="factory-board" className="m-0 text-lg font-semibold">
          Issues in <span className="font-mono">{board?.repository ?? chosen}</span>
        </h2>
        <button ref={refresh} type="button" aria-disabled={busy} onClick={onRefresh}
          className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text aria-disabled:opacity-60">
          Refresh
        </button>
      </div>
      <p role="status" aria-live="polite" className="m-0 text-[13px] text-muted">
        {busy ? 'Reading issues from GitHub…'
          : board ? `${Groups.map((group) => `${board.counts[group.status] ?? 0} ${group.counted}`).join(' · ')}. Read at ${readTime.format(Date.parse(board.readAt))}`
          : ''}
      </p>
      {read.kind === 'failed' && (
        <div className="flex flex-wrap items-center gap-3">
          <p className="m-0 text-[13px] text-attn">{read.message}</p>
          <button type="button" onClick={() => { refresh.current?.focus(); onRefresh() }} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Try again</button>
        </div>
      )}
      {board?.truncated && <p className="m-0 text-[13px] text-muted">Showing the first 200 open issues and pull requests</p>}
      {board && board.items.length === 0 && <p className="m-0 text-muted">{board.repository} has no open issues</p>}
      {board && Groups.map((group) => {
        const items = board.items.filter((item) => item.status === group.status)
        if (items.length === 0) return null // FB4: an empty group is not shown
        const id = `factory-group-${group.status}`
        return (
          <section key={group.status} aria-labelledby={id} className="flex flex-col gap-2">
            <h3 id={id} className="m-0 text-[15px] font-semibold">{`${group.heading} (${items.length})`}</h3>
            {items.map((item) => <IssueCard key={item.number} item={item} repository={board.repository} />)}
          </section>
        )
      })}
    </section>
  )
}

/** FB5: the link is built from the repository and the number, never taken from the answer. */
function IssueCard({ item, repository }: { item: Item; repository: string }) {
  return (
    <article className="flex flex-wrap items-start justify-between gap-3 rounded-lg border border-line bg-surface px-4 py-3">
      <div className="min-w-0">
        <p className="m-0 flex flex-wrap items-baseline gap-2">
          <span className="font-mono text-[13px] text-muted">{`#${item.number}`}</span>
          <span className="break-words text-[15px] font-semibold">{item.title}</span>
          {item.priority && <span className="rounded-full bg-raised px-2 py-px text-xs font-semibold text-muted">{item.priority}</span>}
        </p>
        <p className="m-0 mt-1 text-[13px] text-text">{item.reason}</p>
        {item.parent && (
          <p className="m-0 mt-1 text-xs text-muted">
            {item.parent.title ? `Part of #${item.parent.number} ${item.parent.title}` : `Part of #${item.parent.number}`}
          </p>
        )}
      </div>
      <a href={`https://github.com/${repository}/issues/${item.number}`} target="_blank" rel="noopener noreferrer" aria-label={`Open #${item.number} on GitHub`}
        className="whitespace-nowrap text-[13px] text-accent underline">
        Open on GitHub
      </a>
    </article>
  )
}
