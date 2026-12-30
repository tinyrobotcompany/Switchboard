'use client'

import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent, type RefObject } from 'react'
import { isRepositoryName } from './names'
import { readTerminals } from '../_overview/terminals'

// The Factory tab (docs/rules/FB-factory-board.md): pick a repository Switchboard knows, see its open GitHub issues as
// work. The server works out every status, reason and message (one source); this page only shows them, as text.
// From a Ready issue Simon can start an Agent in Chief (docs/rules/FR-factory-run.md, FR12 to FR15).

type Status = 'ready' | 'inProgress' | 'needsDecision' | 'blocked' | 'notReady'

interface Item {
  number: number
  title: string
  priority: string | null
  status: Status
  reason: string
  parent: { number: number; title: string | null } | null
}

interface Run { issue: number; terminal: string }

interface Board {
  repository: string
  readAt: string
  truncated: boolean
  counts: Record<Status, number>
  items: Item[]
  /** FR11: the going runs, and whether Switchboard knows a folder to start one in. */
  runs: Run[]
  canStart: boolean
}

interface Known { repository: string; uses: string }

type Read = { kind: 'idle' } | { kind: 'reading' } | { kind: 'board'; board: Board } | { kind: 'failed'; message: string; signedOut?: boolean }

const Remembered = 'switchboard.factory.repository'
const Unreadable = "GitHub's answer could not be read. Try again."
const SignedOut = 'If Switchboard restarted, use the tab it opened.'
const SignedOutBoard = `Could not read the issues. ${SignedOut}`
const SignedOutRepositories = `Could not read the repositories. ${SignedOut}`

const isSignedOut = (status: number) => status === 401 || status === 403
const NotStarted = 'Switchboard could not start the Agent in Chief. Try again.'
const Ended = 'Its Agent in Chief has ended. Refresh to start another.'
const Unchecked = 'Could not check its Agent in Chief. Try again.'
const NoTerminal = 'Started, but Switchboard could not read its terminal. Refresh to open it in Sessions.'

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
const keepShown = (shown: Known[] | 'failed' | 'signedOut' | null): Known[] | 'failed' => (Array.isArray(shown) && shown.length > 0 ? shown : 'failed')

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null

/** FB34: an answer is a board only when every field the page shows has the type it is shown as (see Board, Item). */
const isText = (value: unknown): value is string => typeof value === 'string'
const isTextOrNone = (value: unknown) => value === null || value === undefined || isText(value)

const Statuses = new Set<unknown>(['ready', 'inProgress', 'needsDecision', 'blocked', 'notReady'])

const isIssueNumber = (value: unknown) => Number.isInteger(value) && (value as number) > 0

function isItem(item: unknown): item is Item {
  return isObject(item) && isIssueNumber(item.number) && isText(item.title)
    && isTextOrNone(item.priority) && Statuses.has(item.status) && isText(item.reason)
    && (item.parent === null || item.parent === undefined
      || (isObject(item.parent) && isIssueNumber(item.parent.number) && isTextOrNone(item.parent.title)))
}

const isRun = (run: unknown): run is Run => isObject(run) && isIssueNumber(run.issue) && isText(run.terminal)

function isBoard(body: unknown): body is Board {
  return isObject(body)
    && Array.isArray(body.runs) && body.runs.every(isRun) && typeof body.canStart === 'boolean' // FR11: they decide what is offered
    && isText(body.repository) && isRepositoryName(body.repository) && isText(body.readAt) && !Number.isNaN(Date.parse(body.readAt))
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
/** OIF3: a repository a plan card asked to show; a new request each press, even for the same repository (OIF8). */
export interface BoardRequest { repository: string; seq: number }

export function FactoryBoard({ signedIn, shown, onOpenRun = () => {}, request = null, onBusy = () => {}, onTaken = () => {} }: {
  signedIn: boolean
  shown: boolean
  /** FR15: shows Sessions with this terminal selected; called only once a fresh list shows it running. */
  onOpenRun?: (terminal: string) => void
  /** OIF3: Open in Factory asked for this repository. */
  request?: BoardRequest | null
  /** OIF6: whether a read or a start runs, so Open in Factory is unavailable meanwhile. */
  onBusy?: (busy: boolean) => void
  /** OIF11: the board took this request (read or dropped it), so it is never read again. */
  onTaken?: (seq: number) => void
}) {
  if (!signedIn) return <p className="mx-auto max-w-5xl px-6 py-6 text-muted">Sign in to Switchboard to see the factory board.</p>
  return <SignedInBoard shown={shown} onOpenRun={onOpenRun} request={request} onBusy={onBusy} onTaken={onTaken} />
}

function SignedInBoard({ shown, onOpenRun, request, onBusy, onTaken }: {
  shown: boolean; onOpenRun: (terminal: string) => void; request: BoardRequest | null; onBusy: (busy: boolean) => void
  onTaken: (seq: number) => void
}) {
  const [known, setKnown] = useState<Known[] | 'failed' | 'signedOut' | null>(null)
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

  const starts = useStarts(mounted)
  const { readBegins, readEnds, isRunning } = starts

  const show = useCallback(async (repository: string, fromField = false) => {
    if (reading.current || isRunning()) return // FB7: one read at a time; FR14: none while a start runs
    reading.current = true
    readBegins()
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
        readEnds() // FR15: a board read clears the messages; the runs come from the server again
        setRead({ kind: 'board', board: body })
      } else if (isSignedOut(response.status)) {
        readEnds()
        setFieldError(null)
        setRead({ kind: 'failed', message: SignedOutBoard, signedOut: true })
      } else if (fromField && response.status === 400) {
        setChosen(before.chosen)
        setRead(before.read)
        setFieldError(message)
      } else {
        readEnds()
        setFieldError(null)
        setRead({ kind: 'failed', message })
      }
    } catch {
      if (!mounted.current) return
      readEnds()
      setFieldError(null)
      setRead({ kind: 'failed', message: Unreadable })
    } finally {
      reading.current = false
    }
  }, [readBegins, readEnds, isRunning])

  // Each time the tab opens: the known repositories. The first time only: the one shown last, read again (FB2);
  // later, what is on screen stays.
  useEffect(() => {
    if (!shown) return
    let current = true
    void (async () => {
      try {
        const response = await fetch('/api/factory/repositories')
        if (!current) return
        if (isSignedOut(response.status)) {
          setKnown('signedOut')
          return
        }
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

  // OIF3, OIF7: a plan card's request is read once, and before the remembered repository could be.
  const answered = useRef(0)
  const heading = useRef<HTMLHeadingElement>(null)
  const focusHeading = useRef<string | null>(null)
  useEffect(() => {
    if (request === null || request.seq === answered.current) return
    answered.current = request.seq
    onTaken(request.seq) // OIF11: taken once, whatever happens next
    if (reading.current || isRunning()) return // OIF6: a busy board drops it whole
    started.current = true
    focusHeading.current = request.repository
    void show(request.repository)
  }, [request, show, isRunning, onTaken])
  // OIF5: once the board's heading names the plan's repository, it takes focus, once.
  useEffect(() => {
    if (focusHeading.current === null || chosen !== focusHeading.current || !shown) return
    focusHeading.current = null
    heading.current?.focus()
  })

  // Controls that read are unavailable while a read or a start runs (FB7, FR14); only a read says it is reading.
  const busy = read.kind === 'reading' || starts.starting !== null
  useEffect(() => onBusy(busy), [busy, onBusy]) // OIF6
  useEffect(() => () => onBusy(false), [onBusy]) // OIF12: a board that goes is busy no more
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
        {known === 'signedOut' && (
          <p className="m-0 text-[13px] text-attn">{SignedOutRepositories}</p>
        )}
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

      <BoardPart heading={heading} read={read} chosen={chosen} busy={busy} onRefresh={() => chosen && void show(chosen)} starts={starts} mounted={mounted} onOpenRun={onOpenRun} />
    </div>
  )
}

function BoardPart({ heading, read, chosen, busy, onRefresh, starts, mounted, onOpenRun }: {
  heading: RefObject<HTMLHeadingElement | null>; read: Read; chosen: string | null; busy: boolean; onRefresh: () => void
  starts: Starts; mounted: { current: boolean }; onOpenRun: (terminal: string) => void
}) {
  const refresh = useRef<HTMLButtonElement>(null) // FB32: Try again hands focus here before it goes away
  const { focus } = starts
  useEffect(() => { if (focus?.target === 'refresh') refresh.current?.focus() }, [focus]) // FR15: a start with no terminal
  if (chosen === null) return <p className="m-0 text-muted">Choose a repository to see its open issues</p>
  const board = read.kind === 'board' ? read.board : null
  return (
    <section aria-labelledby="factory-board" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="factory-board" ref={heading} tabIndex={-1} className="m-0 text-lg font-semibold">
          Issues in <span className="font-mono">{board?.repository ?? chosen}</span>
        </h2>
        <button ref={refresh} type="button" aria-disabled={busy} onClick={onRefresh}
          className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text aria-disabled:opacity-60">
          Refresh
        </button>
      </div>
      <p role="status" aria-live="polite" className="m-0 text-[13px] text-muted">
        {read.kind === 'reading' ? 'Reading issues from GitHub…'
          : board ? `${Groups.map((group) => `${board.counts[group.status] ?? 0} ${group.counted}`).join(' · ')}. Read at ${readTime.format(Date.parse(board.readAt))}`
          : ''}
      </p>
      {read.kind === 'failed' && (
        <div className="flex flex-wrap items-center gap-3">
          <p className="m-0 text-[13px] text-attn">{read.message}</p>
          {!read.signedOut && (
            <button type="button" onClick={() => { refresh.current?.focus(); onRefresh() }} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Try again</button>
          )}
        </div>
      )}
      {board?.truncated && <p className="m-0 text-[13px] text-muted">Showing the first 200 open issues and pull requests</p>}
      {board && !board.canStart && (
        <p className="m-0 text-[13px] text-muted">{`Switchboard knows no folder of ${board.repository}, so it cannot start an Agent in Chief here.`}</p>
      )}
      {board && board.items.length === 0 && <p className="m-0 text-muted">{board.repository} has no open issues</p>}
      {board && Groups.map((group) => {
        const items = board.items.filter((item) => item.status === group.status)
        if (items.length === 0) return null // FB4: an empty group is not shown
        const id = `factory-group-${group.status}`
        return (
          <section key={group.status} aria-labelledby={id} className="flex flex-col gap-2">
            <h3 id={id} className="m-0 text-[15px] font-semibold">{`${group.heading} (${items.length})`}</h3>
            {items.map((item) => <IssueCard key={item.number} item={item} board={board} starts={starts} mounted={mounted} onOpenRun={onOpenRun} />)}
          </section>
        )
      })}
    </section>
  )
}

/** FB5: the link is built from the repository and the number, never taken from the answer. */
function IssueCard({ item, board, starts, mounted, onOpenRun }: {
  item: Item; board: Board; starts: Starts; mounted: { current: boolean }; onOpenRun: (terminal: string) => void
}) {
  const repository = board.repository
  const number = item.number
  const startButton = useRef<HTMLButtonElement>(null)
  const confirm = useRef<HTMLButtonElement>(null)
  const open = useRef<HTMLButtonElement>(null)
  const { focus } = starts
  useEffect(() => {
    if (focus?.issue !== number) return
    const target = { start: startButton, confirm, open, refresh: null }[focus.target]
    target?.current?.focus()
  }, [focus, number])

  const started = starts.started.get(number)
  const run = started !== undefined ? { terminal: started } : board.runs.find((going) => going.issue === number)
  const asking = starts.asking === number
  const starting = starts.starting === number
  const anyStarting = starts.starting !== null
  const note = starts.notes.get(number)
  const offered = run === undefined && item.status === 'ready' && board.canStart // FR12

  const openRun = async (terminal: string) => {
    starts.setNote(number, null)
    const read = starts.readCount()
    const list = await readTerminals()
    if (!mounted.current || starts.readCount() !== read) return // a board read began since: this card is not that board's
    if (!Array.isArray(list)) starts.setNote(number, Unchecked)
    else if (!list.some((listed) => listed?.id === terminal)) starts.setNote(number, Ended)
    else onOpenRun(terminal)
  }

  const cancel = () => {
    starts.setAsking(null)
    starts.setFocus({ issue: number, target: 'start' })
  }

  return (
    <article className="flex flex-col gap-3 rounded-lg border border-line bg-surface px-4 py-3">
    <div className="flex flex-wrap items-start justify-between gap-3">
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
      <a href={`https://github.com/${repository}/issues/${item.number}`} target="_blank" rel="noopener noreferrer"
        className="whitespace-nowrap text-[13px] text-accent underline">
        {`Open #${item.number} on GitHub`}
      </a>
    </div>
      {run !== undefined && (
        <div className="flex flex-wrap items-center gap-3">
          <span className="text-[13px] font-semibold text-text">Agent in Chief running</span>
          {run.terminal !== null && (
            <button ref={open} type="button" onClick={() => void openRun(run.terminal as string)}
              className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Open in Sessions</button>
          )}
        </div>
      )}
      {offered && !asking && (
        <div>
          <button ref={startButton} type="button" aria-disabled={anyStarting}
            onClick={() => { if (!starts.isRunning()) { starts.setNote(number, null); starts.setAsking(number); starts.setFocus({ issue: number, target: 'confirm' }) } }}
            className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg aria-disabled:opacity-60">
            Start Agent in Chief
          </button>
        </div>
      )}
      {offered && asking && (
        <div className="flex flex-wrap items-center gap-2" onKeyDown={(event) => { if (event.key === 'Escape' && !starting) { event.preventDefault(); cancel() } }}>
          <p className="m-0 text-[13px] text-text">{`Start an Agent in Chief for #${number}? It will ask you about the issue before it plans.`}</p>
          <button ref={confirm} type="button" aria-disabled={starting} onClick={() => void starts.start(repository, number)}
            className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg aria-disabled:opacity-60">
            {starting ? 'Starting…' : 'Start'}
          </button>
          {!starting && <button type="button" onClick={cancel} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Cancel</button>}
        </div>
      )}
      {/* Always there, so a screen reader announces the message when it appears. */}
      <p aria-live="polite" className={note ? 'm-0 text-[13px] text-attn' : 'sr-only'}>{note ?? ''}</p>
    </article>
  )
}

interface Starts {
  /** The issue whose question is open (FR13): one at a time. */
  asking: number | null
  /** The issue being started (FR14): one at a time; `isRunning` says the same without waiting for a render. */
  starting: number | null
  isRunning: () => boolean
  /** FR1, FR15: starts one run, then shows how it went on the card. */
  start: (repository: string, issue: number) => Promise<void>
  /** Runs started from this board since it was read, by issue; null when the answer named no terminal. */
  started: ReadonlyMap<number, string | null>
  /** What each card says about its last start or Open in Sessions (FR15). */
  notes: ReadonlyMap<number, string>
  /** Where focus goes next (FR13, FR15). */
  focus: { issue: number; target: FocusTarget; seq: number } | null
  setAsking: (issue: number | null) => void
  setNote: (issue: number, note: string | null) => void
  setFocus: (focus: { issue: number; target: FocusTarget }) => void
  /** A board read begins: the question closes and no old focus request is kept (FR14). */
  readBegins: () => void
  /** A board read ended with a board or a failure: the messages and the runs started here go (FR15). */
  readEnds: () => void
  /** How many board reads have begun, so an answer that comes after one can be dropped. */
  readCount: () => number
}

type FocusTarget = 'start' | 'confirm' | 'open' | 'refresh'

function useStarts(mounted: { current: boolean }): Starts {
  const [asking, setAsking] = useState<number | null>(null)
  const [starting, setStarting] = useState<number | null>(null)
  const running = useRef(false)
  const [started, setStartedMap] = useState<ReadonlyMap<number, string | null>>(new Map())
  const [notes, setNotes] = useState<ReadonlyMap<number, string>>(new Map())
  const [focus, setFocusState] = useState<Starts['focus']>(null)
  const setStarted = useCallback((issue: number, terminal: string | null) => setStartedMap((current) => new Map(current).set(issue, terminal)), [])
  const setNote = useCallback((issue: number, note: string | null) => setNotes((current) => {
    if (note === null && !current.has(issue)) return current
    const next = new Map(current)
    if (note === null) next.delete(issue)
    else next.set(issue, note)
    return next
  }), [])
  const setFocus = useCallback((next: { issue: number; target: FocusTarget }) =>
    setFocusState((current) => ({ ...next, seq: (current?.seq ?? 0) + 1 })), [])
  const isRunning = useCallback(() => running.current, [])
  const start = useCallback(async (repository: string, issue: number) => {
    if (running.current) return // FR14: one start at a time
    running.current = true
    setStarting(issue)
    let outcome: { terminal: string | null } | { message: string }
    try {
      const response = await fetch('/api/factory/runs', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ repo: repository, issue }),
      })
      const body = await response.json().catch(() => null)
      outcome = response.ok
        ? { terminal: isText(body?.terminal) ? body.terminal : null }
        : { message: isText(body?.message) ? body.message : NotStarted }
    } catch {
      outcome = { message: NotStarted }
    } finally {
      running.current = false
    }
    if (!mounted.current) return
    setStarting(null)
    setAsking(null)
    if ('message' in outcome) {
      setNote(issue, outcome.message)
      setFocus({ issue, target: 'start' })
    } else if (outcome.terminal === null) {
      setStarted(issue, null)
      setNote(issue, NoTerminal)
      setFocus({ issue, target: 'refresh' })
    } else {
      setStarted(issue, outcome.terminal)
      setFocus({ issue, target: 'open' })
    }
  }, [mounted, setNote, setFocus, setStarted])
  const reads = useRef(0)
  const readCount = useCallback(() => reads.current, [])
  const readBegins = useCallback(() => {
    reads.current += 1
    setAsking(null)
    setFocusState(null)
  }, [])
  const readEnds = useCallback(() => {
    setStartedMap(new Map())
    setNotes(new Map())
  }, [])
  return { asking, starting, isRunning, start, started, notes, focus, setAsking, setNote, setFocus, readBegins, readEnds, readCount }
}
