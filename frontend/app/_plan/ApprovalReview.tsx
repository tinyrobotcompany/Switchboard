'use client'

import { Markdown } from '../_overview/Markdown'
import { planDate } from './planDate'
import { useEffect, useRef, useState, type ReactNode, type RefObject } from 'react'
import { Delivery, complete, prdComplete, backlogComplete, decisionsComplete, decisionTitle, pending, type Receipt } from './Activity'
import { instruction } from './progress'
import { createPortal } from 'react-dom'
import { readStackReview, sendDecision, type PlanEntry, type PlanReplyItem, type Decisions, type Prd, type StackReview } from './api'

// Simon reads a plan's stack review here and approves it or requests changes, never in the planner's terminal
// (Simon, 2026-12-17; rules APU1–APU19 in docs/rules/APU-plan-approvals-ui.md).

const secondary = 'rounded-lg border border-line px-3 py-1.5 text-[13px] text-text disabled:opacity-50'
const primary = 'rounded-lg bg-accent px-4 py-2 text-[14px] font-semibold text-bg disabled:opacity-50'
/** As the server counts it: UTF-16 units, as JavaScript's length does (APU14). */
const CommentMaxLength = 4000

// `revision`: the server read the review at it (APB20); `readFor`: the list's revision the read was asked for.
type Loaded = { kind: 'loading' } | { kind: 'refused'; error: string } | { kind: 'shown'; title: string; review: StackReview | Prd | Decisions; revision: number; readFor: number; questions: PlanEntry['plan']['questions'] }
type Ending = 'revised' | 'gone' | 'unreadable' | 'movedOn' | 'sentElsewhere'
type Decision = 'approve' | 'request'

/**
 * The review of one approval, opened from its plan's row. `entry` is the plan as last read, or null once it left the
 * list; the view stays open either way, so Simon sees what happened and keeps a comment he typed (APU12).
 */
export function ApprovalReview({ entry, ended, approval, outputId, onClose, onSent }: {
  entry: PlanEntry | null
  ended: boolean
  approval: string
  outputId: string
  onClose: () => void
  onSent: (receipt: Receipt) => void
}) {
  // Fixed when it opens: the plan's id, what the approval is for, and the revision the review is read at.
  const [opened] = useState(() => ({
    planId: entry?.plan.id ?? '',
    existing: entry?.plan.repository.isNew === false,
    what: entry?.workflow?.approvals.find((item) => item.id === approval)?.what ?? null,
    revision: entry?.plan.revision ?? 0,
  }))
  const { planId } = opened
  const prd = approval === 'A2'
  const adrs = approval === 'A3'
  const backlog = approval === 'A5' && outputId === 'backlog'
  const documentReview = prd || adrs || backlog
  const existing = adrs ? opened.existing : undefined
  const subject = backlog ? 'backlog' : adrs ? 'architecture decisions' : prd ? 'PRD' : 'stack review'
  const [{readAt, questions}, setRead] = useState(() => ({readAt: opened.revision, questions: entry?.plan.questions ?? []}))
  const [loaded, setLoaded] = useState<Loaded>({ kind: 'loading' })
  // A re-read the server refused: the last review stays, with why and "Read again" (APU19).
  const [readError, setReadError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [updated, setUpdated] = useState(false)
  const [note, setNote] = useState('')
  const [part, setPart] = useState('')
  const [saved, setSaved] = useState('')
  const [requesting, setRequesting] = useState(false)
  const [comment, setComment] = useState('')
  const [confirming, setConfirming] = useState<Decision | null>(null)
  const [sending, setSending] = useState(false)
  const [result, setResult] = useState<Receipt | null>(null)
  const [error, setError] = useState<string | null>(null)
  const inFlight = useRef(false)
  const heading = useRef<HTMLHeadingElement>(null)
  const focused = useRef(false)
  const approveButton = useRef<HTMLButtonElement>(null)
  const sendButton = useRef<HTMLButtonElement>(null)
  const returnTo = useRef<RefObject<HTMLButtonElement | null> | null>(null)

  // Read when it opens, and again when the planner writes a new revision while it still waits (APU2, APU19).
  useEffect(() => {
    let live = true
    readStackReview(planId, outputId, prd, existing).then((read) => {
      if (!live) return
      if ('error' in read) {
        // Nothing shown yet: the refusal is all there is. Shown before: it stays, and the refusal goes beside it.
        setLoaded((last) => (last.kind === 'shown' ? last : { kind: 'refused', error: read.error }))
        setReadError(read.error)
        return
      }
      setReadError(null)
      // The review GET can be ahead of the list. S3/S4 prompts are fixed before S5 begins.
      setLoaded({ kind: 'shown', title: read.output.title, review: read.review, revision: read.revision, readFor: readAt, questions })
    })
    return () => { live = false }
  }, [planId, outputId, prd, existing, readAt, questions, attempt])

  // Focus goes to the heading once, when the review is first shown (APU11).
  useEffect(() => {
    if (loaded.kind === 'shown' && !focused.current) {
      focused.current = true
      heading.current?.focus()
    }
  }, [loaded.kind])

  // Simon's own send, from its start: nothing read meanwhile ends the view or calls it "from elsewhere" (APU9).
  const own = sending || result !== null
  const wait = entry?.plan.waitingFor
  const anotherDraft = documentReview && wait?.kind === 'approval' && wait.approval === approval
    && ((wait.approvalRevision ?? entry!.plan.revision) > opened.revision
      || wait.step !== (backlog ? 'S9' : adrs ? 'S7' : 'S6') || wait.outputs.length !== 1 || wait.outputs[0] !== outputId)
  const ending = own ? null : anotherDraft ? 'revised' : endingOf(entry, approval)
  // A new revision while it still waits for this approval: read the review again and say so (APU19). A read that
  // changes nothing changes nothing here (APU12).
  const revision = entry?.plan.revision ?? readAt
  if (!own && ending === null && revision !== readAt) {
    setRead({readAt: revision, questions: entry?.plan.questions ?? []})
    setUpdated(true)
    setConfirming(null)
  }
  // The plan moved on underneath: an open question closes and nothing is sent (APU12). Adjusted while rendering, as
  // React documents for state that follows new data.
  if (ending !== null && confirming !== null) setConfirming(null)

  // Focus goes back to the button that opened the question once it has closed (APU11).
  const wasConfirming = useRef(false)
  useEffect(() => {
    if (wasConfirming.current && confirming === null && !sending && ending === null && result === null) returnTo.current?.current?.focus()
    wasConfirming.current = confirming !== null
  }, [confirming, sending, ending, result])

  // Until the review of the plan's current revision is shown (being read, or its read refused), nothing is sent for
  // an older one (APU19).
  const rereading = loaded.kind === 'shown' && loaded.readFor !== readAt
  const busy = sending || rereading

  const sendComment = async (issueApproval = false) => {
    const text = issueApproval ? `Approved issue ${part}.` : note
    if (inFlight.current || loaded.kind !== 'shown' || busy || !text.trim() || text.length > CommentMaxLength) return
    inFlight.current = true
    setSending(true)
    setSaved('')
    setError(null)
    const result = await sendDecision(planId, loaded.revision, {
      kind: 'comment', target: approval, text, part: part ? { output: outputId, id: part } : null,
    })
    setSending(false)
    inFlight.current = false
    if ('error' in result) return setError(result.error)
    setNote('')
    setSaved((issueApproval ? 'Issue approval saved. ' : 'Comment saved. ') + ('message' in result ? result.message : 'The review is still open.'))
  }

  const ask = (decision: Decision) => {
    returnTo.current = decision === 'approve' ? approveButton : sendButton
    setError(null)
    setConfirming(decision)
  }

  const send = async () => {
    if (inFlight.current || confirming === null || loaded.kind !== 'shown' || rereading) return
    inFlight.current = true
    const reply: PlanReplyItem = confirming === 'approve'
      ? { kind: 'approve', target: approval, text: null }
      : { kind: 'requestChanges', target: approval, text: comment }
    setSending(true)
    const answer = await sendDecision(planId, loaded.revision, reply)
    setSending(false)
    setConfirming(null)
    inFlight.current = false
    if ('error' in answer) {
      setError(answer.error)
      return
    }
    const receipt = { revision: loaded.revision, result: answer, kind: reply.kind, targets: [approval], backlog }
    setResult(receipt)
    onSent(receipt)
  }

  const [expanded, setExpanded] = useState(false)
  const panel = useRef<HTMLDivElement>(null)
  useEffect(() => { if (result) panel.current?.focus() }, [result])

  const length = comment.length
  const unsentNote = documentReview && note.trim() !== ''
  const commentProblem = comment.trim() === '' || length > CommentMaxLength

  return (
    <>
      <section aria-label={`${backlog ? "Backlog" : adrs ? "Architecture decisions" : prd ? "PRD" : "Stack review"} for ${approval}`} className="flex flex-col gap-4 rounded-xl border border-line bg-surface p-6">
        {result && loaded.kind === 'shown' ? (
          <>
            <div ref={panel} tabIndex={-1} role="status" aria-label="Decision sent"
              className="flex flex-col items-start gap-3 rounded-xl border border-working/50 bg-working/5 p-5 focus-visible:outline-accent">
              <h2 className="m-0 text-xl font-bold">{decisionTitle(result.kind, approval, backlog)}</h2>
              {result.kind === 'requestChanges' && <blockquote className="m-0 max-w-full whitespace-pre-wrap break-words border-l-2 border-line pl-3">{comment}</blockquote>}
              {!entry ? <p>This plan is no longer there.</p> : entry.unreadable ? <p>This plan cannot be read right now.</p>
                : pending(entry, result) && entry.plan.waitingFor?.approval === approval
                  ? <Delivery receipt={result} ended={ended} />
                  : result.kind === 'approve' ? <p>{backlog ? backlogComplete : adrs ? decisionsComplete : prd ? prdComplete : complete}</p> : <p>{entry.plan.waitingFor?.approval === approval
                    ? 'The revised review is ready. Return to plans to review it.' : `The planner is revising the ${subject}.`}</p>}
            </div>
            <div className="flex flex-wrap gap-3">
              <button type="button" className={primary} onClick={onClose}>Back to plans</button>
              <button type="button" className={secondary} aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
                {expanded ? 'Hide' : 'Show'} the {subject} you {result.kind === 'approve' ? 'approved' : 'asked to change'}
              </button>
            </div>
            {expanded && <ReviewContent backlog={backlog} loaded={loaded} />}
          </>
        ) : <>
        <div className="flex flex-wrap items-baseline justify-between gap-2">
          <p className="m-0 text-[13px] text-muted">{entry?.plan.idea ?? ''}</p>
          <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
        </div>

        {loaded.kind === 'loading' && <p className="m-0 text-muted">Loading the {subject}…</p>}
        {loaded.kind === 'refused' && <p role="alert" className="m-0 text-attn">{loaded.error}</p>}

        {loaded.kind === 'shown' && (
          <>
            <div className="flex flex-col gap-1">
              <h2 ref={heading} tabIndex={-1} className="m-0 text-[20px] font-bold outline-none">{loaded.title}</h2>
              <p className="m-0 text-[14px]">
                <span className="font-semibold">Approval {approval}</span>
                {!adrs && opened.what && <> · <span>{instruction(opened.what)}</span></>}
              </p>
              {!('markdown' in loaded.review) && <p className="m-0 text-[13px] text-muted">{madeAgainst(loaded.review)}</p>}
            </div>

            <Outcome ending={ending} approval={approval} updated={updated && !own && !rereading} comment={[note, comment].filter(Boolean).join('\n')} />

            {documentReview && <ReviewContent backlog={backlog} loaded={loaded} />}
            {ending === null && result === null && (
              <div className="flex flex-col gap-3">
                {'markdown' in loaded.review && <fieldset disabled={busy} className="flex flex-col gap-2 rounded-lg border border-line p-4 text-sm">
                  <legend className="px-1 font-semibold">Leave a comment</legend>
                  <label htmlFor="prd-part">Comment on</label>
                  <select id="prd-part" value={part} onChange={event => setPart(event.target.value)} className="max-w-full rounded-lg border border-line bg-bg p-2">
                    <option value="">{backlog ? 'Whole backlog' : adrs ? 'All decisions' : 'Whole PRD'}</option>
                    {loaded.review.parts.map(item => <option key={item.id} value={item.id}>{adrs ? item.id+' · ' : ''}{item.label}</option>)}
                  </select>
                  {backlog && <div className="flex flex-wrap gap-2">
                    {part && <button className={secondary} disabled={unsentNote || !!comment.trim()} onClick={() => sendComment(true)}>Approve issue</button>}
                    {part && <button className={secondary} disabled={unsentNote || !!comment.trim()} onClick={() => { setRequesting(true); setComment('Revise ' + part + ' before approval.') }}>Send issue back</button>}
                    <button className={secondary} disabled={unsentNote || !!comment.trim()} onClick={() => {
                      setRequesting(true)
                      setComment(part ? 'Remove ' + part + ' and update dependencies.' : 'Remove the entire backlog and draft a replacement.')
                    }}>{part ? 'Remove issue' : 'Remove backlog'}</button>
                    <p className="w-full text-muted">Issue approval records feedback. Only Approve A5 approves the whole backlog. Review any change request below before sending.</p>
                  </div>}
                  <label htmlFor="prd-note">Comment</label>
                  <textarea id="prd-note" rows={3} maxLength={CommentMaxLength} value={note}
                    onChange={event => { setNote(event.target.value); setSaved('') }} className="rounded-lg border border-line bg-bg p-2" />
                  <div className="flex flex-wrap items-center gap-3">
                    <button className={secondary} disabled={!note.trim() || (!!part && !loaded.review.parts.some(item => item.id === part))} onClick={() => sendComment()}>Send comment</button>
                    <span className="text-muted">{unsentNote ? 'Send or clear your comment before deciding.' : 'To get a revised draft, request changes below.'}</span>
                  </div>
                  {saved && <p role="status">{saved}</p>}
                </fieldset>}
                <div className="flex flex-wrap gap-2">
                  {!existing && <button ref={approveButton} type="button" className={primary} disabled={busy || unsentNote || (documentReview && !!comment.trim())} onClick={() => ask('approve')}>Approve {approval}</button>}
                  <button type="button" className={secondary} disabled={busy} onClick={() => { setRequesting(true); setError(null) }}>Request changes</button>
                </div>
                {requesting && (
                  <div className="flex max-w-[720px] flex-col gap-2">
                    <label className="flex flex-col gap-1 text-[14px] font-semibold">
                      What should change?
                      <textarea value={comment} onChange={(event) => setComment(event.target.value)} rows={4}
                        className="w-full rounded-lg border border-line bg-bg px-3 py-2 text-[14px] font-normal text-text" />
                    </label>
                    <div className="flex items-center justify-between gap-2">
                      <span className={`text-xs ${length > CommentMaxLength ? 'text-attn' : 'text-muted'}`}>
                        {`${length.toLocaleString('en-US')} / ${CommentMaxLength.toLocaleString('en-US')}`}
                      </span>
                      <button ref={sendButton} type="button" className={primary} disabled={busy || unsentNote || commentProblem} onClick={() => ask('request')}>Send</button>
                    </div>
                  </div>
                )}
                {readError && (
                  <div className="flex flex-wrap items-center gap-2">
                    <p role="alert" className="m-0 text-[13px] text-attn">{readError}</p>
                    <button type="button" className={secondary} onClick={() => setAttempt((n) => n + 1)}>Read again</button>
                  </div>
                )}
                {error && !readError && <p role="alert" className="m-0 text-[13px] text-attn">{error}</p>}
              </div>
            )}

            {!documentReview && <ReviewContent backlog={backlog} loaded={loaded} />}
          </>
        )}
        </>}
      </section>

      {confirming !== null && ending === null && (
        <Confirm
          title={confirming === 'approve' ? `Approve the ${subject}?` : `Request changes to the ${subject}?`}
          text={confirming === 'approve' ? (backlog ? 'This approves the whole backlog. No issues will be published in this step.' : adrs ? 'This completes S7 and keeps the documents with this plan.' : prd ? 'The planner will draft the architecture decisions next.' : 'This confirms the technology choices for the PRD.') : 'The planner reads your comment and revises the review.'}
          confirm={confirming === 'approve' ? 'Approve' : 'Send request'}
          sending={sending}
          onCancel={() => setConfirming(null)}
          onConfirm={send}
        />
      )}
    </>
  )
}

/** Why the view no longer offers the decision, from the plan as last read; null while it still can (APU12). */
function endingOf(entry: PlanEntry | null, approval: string): Ending | null {
  if (entry === null) return 'gone'
  if (entry.unreadable) return 'unreadable'
  const waiting = entry.plan.waitingFor
  if (waiting?.kind !== 'approval' || waiting.approval !== approval) return 'movedOn'
  return (entry.sent ?? []).includes(approval) ? 'sentElsewhere' : null
}

function ReviewContent({ loaded, backlog }: { backlog: boolean; loaded: Extract<Loaded, {kind: 'shown'}> }) {
  const {review} = loaded
  if ('decisions' in review) return (
    <div className="flex min-w-0 flex-col gap-3 [overflow-wrap:anywhere]">
      {review.pullRequest && <p>To approve A3, <a className="text-accent underline" href={review.pullRequest} target="_blank" rel="noopener noreferrer">review and merge the documentation PR</a>. Then ask the planner to verify the merge.</p>}
      <article className="overflow-x-auto rounded-lg border border-line bg-bg p-4">
        <Markdown document text={review.markdown} />
      </article>
      {review.decisions.map((record,i) => (
        <details key={record.file} className="overflow-x-auto rounded-lg border border-line bg-bg p-4">
          <summary className="cursor-pointer font-semibold">{review.parts[i].id} · {record.title}</summary>
          <Markdown document text={record.markdown} />
        </details>
      ))}
    </div>
  )
  return 'markdown' in loaded.review
    ? <article aria-label={backlog ? "Backlog draft" : "PRD draft"} className="min-w-0 overflow-x-auto rounded-lg border border-line bg-bg p-5 [overflow-wrap:anywhere]">
        <Markdown document text={loaded.review.markdown} />
      </article>
    : <ReviewTable review={loaded.review} questions={loaded.questions} />
}

function madeAgainst({ standard }: StackReview): string {
  return `Made against ${standard.file}, section "${standard.section}", read ${planDate(standard.readAt)}`
}

const EndingText: Record<Ending, (approval: string) => string> = {
  revised: approval => approval === 'A5' ? 'The backlog has changed. Return to plans to review the current draft.' : approval === 'A3' ? 'The architecture decisions have changed. Return to plans to review the current draft.' : 'The PRD has changed. Return to plans to review the current draft.',
  gone: () => 'This plan is no longer there.',
  unreadable: () => 'This plan cannot be read right now.',
  movedOn: (approval) => `This plan no longer waits for ${approval}.`,
  sentElsewhere: (approval) => `A decision on ${approval} is already sent.`,
}

/** What happened: Simon's send, the plan moving on underneath (with a comment kept as not sent), or a new revision. */
function Outcome({ ending, approval, updated, comment }: {
  ending: Ending | null; approval: string; updated: boolean; comment: string
}) {
  if (ending) {
    return (
      <div className="flex flex-col gap-2">
        <p role="status" className="m-0 text-[15px] text-attn">{EndingText[ending](approval)}</p>
        {comment.trim() !== '' && (
          <figure aria-label="Comment not sent" className="m-0 flex flex-col gap-1 rounded-lg border border-line bg-bg p-3">
            <figcaption className="text-xs font-semibold text-attn">Not sent</figcaption>
            <p className="m-0 whitespace-pre-wrap text-[14px]">{comment}</p>
          </figure>
        )}
      </div>
    )
  }
  return updated ? <p role="status" className="m-0 text-[14px] text-attn">The planner updated the plan. This is the review as it is now.</p> : null
}

const ProposalText = { keep: 'Use standard', change: 'Use alternative', notApplicable: 'Not required' } as const

/** One row group per layer, in the review's order, each with its own facts (APU4); every string as text (APU5). */
function ReviewTable({ review, questions }: { review: StackReview; questions: PlanEntry['plan']['questions'] }) {
  const prompts = new Map(questions.filter(q => typeof q.text === 'string').map(q => [q.id, q.text]))
  const labels = new Map(review.layers.map((layer) => [layer.id, layer.label]))
  return (
    <>
      <p className="m-0 text-sm text-muted">The planner compared your organisation’s standard technology stack with what this project needs. Approving A1 confirms the recommended technology choices for this project and completes the technology review.</p>
      {/* Wide content scrolls here, never the page (APU6). */}
      <div className="overflow-x-auto rounded-lg border border-line">
        <table aria-label="Stack review" className="w-full min-w-[720px] table-fixed [overflow-wrap:anywhere] border-collapse text-left text-[13px]">
          <thead className="bg-raised text-muted">
            <tr>
              {['Technology layer', 'Standard technology', 'Recommended technology', 'Recommendation'].map((name) => (
                <th key={name} scope="col" className="px-3 py-2 font-semibold">{name}</th>
              ))}
            </tr>
          </thead>
          {review.layers.map((layer) => (
            <tbody key={layer.id} className="border-t border-line">
              <tr className="align-top">
                <th scope="rowgroup" className="px-3 pt-3 text-[14px] font-semibold">{layer.label}</th>
                <td className="px-3 pt-3 text-muted">{layer.standard}</td>
                <td className="px-3 pt-3">
                  {layer.proposal === 'keep' ? layer.standard : layer.proposal === 'change' ? layer.choice : '—'}
                </td>
                <td className="px-3 pt-3">
                  <p className={layer.proposal === 'change' ? 'font-semibold text-attn' : 'font-semibold'}>{ProposalText[layer.proposal]}</p>
                  {layer.adr && <p className="m-0 text-muted">{`ADR: ${layer.adr.trim().replace(/^(?:ADR\s*:\s*)+/i, '')}`}</p>}
                </td>
              </tr>
              <tr>
                <td colSpan={4} className="px-3 pb-2">
                  <details>
                    <summary className="cursor-pointer py-2 text-accent">
                      Why this recommendation?<span className="sr-only"> {layer.label}</span>
                    </summary>
                    <div className="grid gap-4 bg-raised p-3 md:grid-cols-3">
                      <div>
                        <h4 className="font-semibold">Reason</h4>
                        <Lines>
                          <p className="m-0">{layer.reason}</p>
                          {layer.basedOn.length > 0 && <div className="text-muted">
                            Based on
                            <ul className="m-0 pl-4">{layer.basedOn.map((id, index) =>
                              <li key={index}>{prompts.get(id) || `Question unavailable (${id})`}</li>)}</ul>
                          </div>}
                        </Lines>
                      </div>
                      <div>
                        <h4 className="font-semibold">Alternatives</h4>
                        <ul className="m-0 flex list-none flex-col gap-2 p-0">
                          {layer.alternatives.map((alternative, index) => (
                            <li key={index}>
                              <Lines>
                                <p className="m-0 font-semibold">{alternative.name}</p>
                                <p className="m-0">{`For: ${alternative.for}`}</p>
                                <p className="m-0">{`Against: ${alternative.against}`}</p>
                              </Lines>
                            </li>
                          ))}
                        </ul>
                      </div>
                      <div>
                        <h4 className="font-semibold">Facts checked</h4>
                        <ul className="m-0 flex list-none flex-col gap-2 p-0">
                          {review.facts.filter((fact) => fact.layer === layer.id).map((fact, index) => (
                            <li key={index}>
                              <Lines>
                                <p className="m-0">{fact.fact}</p>
                                {/* A source is text, never a link (APU5). */}
                                <p className="m-0 break-all text-muted">{fact.source}</p>
                                <p className="m-0 text-muted">{`checked ${planDate(fact.checkedAt)}`}</p>
                              </Lines>
                            </li>
                          ))}
                        </ul>
                      </div>
                    </div>
                  </details>
                </td>
              </tr>
            </tbody>
          ))}
        </table>
      </div>
      {review.standardChanges.length > 0 && (
        <div className="flex flex-col gap-2">
          <h3 className="m-0 text-[15px] font-semibold">Changes to the standard</h3>
          <ul aria-label="Changes to the standard" className="m-0 flex flex-col gap-1 pl-5">
            {review.standardChanges.map((change, index) => (
              <li key={index}>{`${labels.get(change.layer) ?? change.layer}: ${change.proposal}`}</li>
            ))}
          </ul>
        </div>
      )}
    </>
  )
}

function Lines({ children }: { children: ReactNode }) {
  return <div className="flex flex-col gap-0.5">{children}</div>
}

/**
 * Asks before a decision is sent (APU7, APU8). Everything behind it is inert while it is open, the Sessions and Plan
 * tabs included (APU11); focus starts on its confirming button and Tab stays inside; Escape and an outside click
 * cancel it, never while sending (APU9).
 */
export function Confirm({ title, text, confirm, sending, onCancel, onConfirm }: {
  title: string; text: ReactNode; confirm: string; sending: boolean; onCancel: () => void; onConfirm: () => void
}) {
  const box = useRef<HTMLDivElement>(null)
  const confirmButton = useRef<HTMLButtonElement>(null)
  const pressedOutside = useRef(false)
  const [host] = useState(() => (typeof document === 'undefined' ? null : document.createElement('div')))

  // The page behind, everything but this dialog, takes no pointer or key while it is open.
  useEffect(() => {
    if (!host) return
    document.body.appendChild(host)
    const made = [...document.body.children].filter((element) => element !== host && !element.hasAttribute('inert'))
    for (const element of made) element.setAttribute('inert', '')
    return () => {
      for (const element of made) element.removeAttribute('inert')
      host.remove()
    }
  }, [host])
  useEffect(() => confirmButton.current?.focus(), [])
  useEffect(() => {
    const keys = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault()
        if (!sending) onCancel()
      } else if (event.key === 'Tab') {
        const buttons = [...(box.current?.querySelectorAll<HTMLButtonElement>('button:not([disabled])') ?? [])]
        event.preventDefault()
        if (buttons.length === 0) return
        const at = buttons.indexOf(document.activeElement as HTMLButtonElement)
        const next = at < 0 ? (event.shiftKey ? buttons.length - 1 : 0) : (at + (event.shiftKey ? buttons.length - 1 : 1)) % buttons.length
        buttons[next].focus()
      }
    }
    document.addEventListener('keydown', keys)
    return () => document.removeEventListener('keydown', keys)
  }, [sending, onCancel])

  if (!host) return null
  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-bg/80 p-6"
      onMouseDown={(event) => { pressedOutside.current = event.target === event.currentTarget }}
      onClick={(event) => { if (event.target === event.currentTarget && pressedOutside.current && !sending) onCancel() }}>
      <div ref={box} role="dialog" aria-modal="true" aria-labelledby="decision-title" tabIndex={-1}
        className="flex w-full max-w-[460px] flex-col gap-3 rounded-xl border border-line bg-surface p-6 text-text">
        <h3 id="decision-title" className="m-0 text-[17px] font-semibold">{title}</h3>
        {typeof text === 'string' ? <p className="m-0 text-[14px]">{text}</p> : <div className="flex flex-col gap-2 text-[14px]">{text}</div>}
        <div className="mt-2 flex flex-wrap justify-end gap-2">
          <button type="button" className={secondary} disabled={sending} onClick={onCancel}>Cancel</button>
          <button ref={confirmButton} type="button" className={primary} disabled={sending} onClick={onConfirm}>{sending ? 'Sending…' : confirm}</button>
        </div>
      </div>
    </div>,
    host,
  )
}
