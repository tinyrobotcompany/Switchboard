'use client'

import { useEffect, useRef, useState } from 'react'
import { sendReplies, type PlanReplyItem, type PlanState, type SendResult } from './api'
import { PlanChanged, clearDraft, countsOf, givenOf, loadDraft, problemOf, progressOf, questionsToAnswer, repliesOf, saveDraft, type Draft, type DraftAnswer } from './answers'

const field = 'w-full rounded-lg border border-line bg-bg px-3 py-2 text-[14px] text-text'
const secondary = 'rounded-lg border border-line px-3 py-1.5 text-[13px] text-text disabled:opacity-50'
const primary = 'rounded-lg bg-accent px-4 py-2 text-[14px] font-semibold text-bg disabled:opacity-50'

/**
 * Simon answers the planner's questions here, one at a time, never in its terminal (#173, #171, Simon 2026-12-16).
 * The answers are kept as a draft on this computer until he sends them all at once; the planner then reads them.
 */
export function AnswerForm({ plan, sent = [], onClose, onSent }: { plan: PlanState; sent?: string[]; onClose: () => void; onSent: () => void }) {
  return plan.waitingFor?.kind === 'followUpsDone'
    ? <FollowUpsDone plan={plan} onClose={onClose} onSent={onSent} />
    : <Questions plan={plan} sent={sent} onClose={onClose} onSent={onSent} />
}

function Questions({ plan, sent, onClose, onSent }: { plan: PlanState; sent: string[]; onClose: () => void; onSent: () => void }) {
  const questions = questionsToAnswer(plan, sent)
  const [kept] = useState(() => loadDraft(plan.id, questions))
  const [draft, setDraft] = useState<Draft>(kept.answers)
  // The revision Simon saw when he wrote these answers (R24): sent as is, so a plan that changed is noticed.
  const [seen, setSeen] = useState(kept.revision ?? plan.revision)
  // The question shown, by id: one answered meanwhile leaves, and the form stays on the question Simon was on.
  const [shownId, setShownId] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [result, setResult] = useState<SendResult | null>(null)
  // Send asks first (F2); the button it returns focus to (F7).
  const [confirming, setConfirming] = useState(false)
  const sendButton = useRef<HTMLButtonElement>(null)
  // Focus goes back to Send whenever the confirmation closes, once Send can take it again (F10).
  const wasConfirming = useRef(false)
  useEffect(() => {
    if (wasConfirming.current && !confirming && !sending) sendButton.current?.focus()
    wasConfirming.current = confirming
  }, [confirming, sending])
  // A question answered meanwhile (in the terminal) leaves the form, and its draft with it (A8).
  const asked = new Set(questions.map((q) => q.id))
  const current = Object.fromEntries(Object.entries(draft).filter(([id]) => asked.has(id)))
  const found = questions.findIndex((q) => q.id === shownId)
  const at = found >= 0 ? found : 0
  const question = questions[at]
  // The confirmation follows the plan's refresh: nothing (sendable) left, and it closes (F13).
  const sendable = repliesOf(questions, current).length > 0
    && questions.every((q) => !current[q.id] || problemOf(q.id, current[q.id]) === null)
  // Adjusted while rendering, as React documents for state that follows new data.
  if (confirming && !sending && !sendable) setConfirming(false)

  if (result && !('error' in result)) return <Done result={result} onClose={onClose} />
  if (!question) {
    return (
      <section aria-label="Answer the planner's questions" className="flex flex-col gap-3 rounded-xl border border-line bg-surface p-6">
        <p className="m-0">No questions are waiting for you.</p>
        <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
      </section>
    )
  }

  const given: DraftAnswer | undefined = current[question.id]
  const notApplicable = given?.kind === 'notApplicable'
  const text = given && given.kind !== 'later' ? given.text : ''
  const replies = repliesOf(questions, current)

  const update = (next: Draft) => {
    setDraft(next)
    saveDraft(plan.id, seen, next)
  }
  const setText = (value: string) => update({ ...current, [question.id]: { kind: notApplicable ? 'notApplicable' : 'answer', text: value } })
  /** Moves on only when what is given here can be sent (or nothing is given). */
  const go = (step: number) => {
    const problem = given ? problemOf(question.id, given) : null
    if (problem && step > 0) {
      setError(problem)
      return
    }
    setError(null)
    setShownId(questions[Math.min(Math.max(at + step, 0), questions.length - 1)].id)
  }
  /** Changed since he wrote them: he checks them first, and the next Send is for what he now sees (R24, F9). */
  const changed = () => {
    if (plan.revision === seen) return false
    setConfirming(false)
    setError(PlanChanged)
    setSeen(plan.revision)
    saveDraft(plan.id, plan.revision, current)
    return true
  }
  const askToSend = () => {
    if (changed()) return
    setError(null)
    setConfirming(true)
  }
  /** Back to the questions (F4, F6): nothing sent, every answer kept, the first question with nothing yet shown. */
  const backToQuestions = () => {
    if (sending) return // Not while the answers are being sent (F12).
    setConfirming(false)
    const first = questions.find((q) => givenOf(q, current) === 'open')
    if (first) setShownId(first.id)
  }
  const send = async (items: PlanReplyItem[]) => {
    if (sending || items.length === 0) return // Sent once, and never an empty list (boundary f, F13).
    if (changed()) return // Checked again on the confirmation's Send (F9).
    setSending(true)
    setError(null)
    const sent = await sendReplies(plan.id, seen, items)
    setSending(false)
    setConfirming(false)
    if ('error' in sent) {
      setError(sent.error) // Every answer is kept (A9).
      return
    }
    clearDraft(plan.id)
    setResult(sent)
    onSent()
  }
  // One highlighted button at most (F1): Next once the shown question has something, Send on the last one.
  const answered = givenOf(question, current) !== 'open'
  const last = at === questions.length - 1
  const problems = questions.map((q) => (current[q.id] ? problemOf(q.id, current[q.id]) : null)).find((p) => p !== null) ?? null

  return (
    <>
    {/* Behind the confirmation, the form cannot be reached (F11). */}
    <form aria-label="Answer the planner's questions" onSubmit={(e) => e.preventDefault()} inert={confirming}
      className="flex flex-col gap-4 rounded-xl border border-line bg-surface p-6">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <p className="m-0 text-[13px] text-muted">{plan.idea}</p>
        <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
      </div>
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="m-0 text-[15px] font-semibold">Question {at + 1} of {questions.length}</h3>
        <span className="text-xs text-muted">{progressOf(questions, current)}</span>
      </div>
      <div aria-hidden className="h-1.5 w-full overflow-hidden rounded-full bg-line">
        <div className="h-full bg-accent" style={{ width: `${(replies.length / questions.length) * 100}%` }} />
      </div>
      <p className="m-0 text-[17px]">{question.text}</p>
      {!notApplicable && (question.options ?? []).length > 0 && (
        <div className="flex flex-wrap gap-2">
          {(question.options ?? []).slice(0, 6).map((option) => (
            <button key={option} type="button" aria-pressed={text === option} onClick={() => setText(option)}
              className={`rounded-full border px-3 py-1.5 text-left text-[13px] ${text === option ? 'border-accent text-accent' : 'border-line text-text'}`}>
              {option}
            </button>
          ))}
        </div>
      )}
      <label htmlFor="plan-answer" className="text-[13px] text-muted">{notApplicable ? 'Why does it not apply?' : 'Your answer'}</label>
      <textarea id="plan-answer" rows={4} value={text} onChange={(e) => setText(e.target.value)}
        aria-invalid={error ? true : undefined} aria-describedby={error ? 'plan-answer-error' : undefined} className={field} />
      {given?.kind === 'later' && <p className="m-0 text-xs text-muted">Left for later.</p>}
      {error && <p id="plan-answer-error" role="alert" className="m-0 text-[13px] text-attn">{error}</p>}
      <div className="flex flex-wrap items-center gap-2">
        <button type="button" className={secondary} onClick={() => go(-1)} disabled={at === 0}>Back</button>
        <button type="button" className={answered && !last ? primary : secondary} onClick={() => go(1)} disabled={last}>Next</button>
        <button type="button" className={secondary} onClick={() => {
          update({ ...current, [question.id]: { kind: 'later' } })
          setError(null)
          setShownId(questions[Math.min(at + 1, questions.length - 1)].id)
        }}>Later</button>
        <button type="button" className={secondary} onClick={() => update({ ...current, [question.id]: { kind: notApplicable ? 'answer' : 'notApplicable', text } })}>
          {notApplicable ? 'It applies' : 'Not applicable'}
        </button>
        <span className="flex-1" />
        <button ref={sendButton} type="button" className={answered && last ? primary : secondary}
          disabled={sending || replies.length === 0 || problems !== null} onClick={askToSend}>
          {`Send ${replies.length} ${replies.length === 1 ? 'answer' : 'answers'} to the planner`}
        </button>
      </div>
      {problems && problems !== error && replies.length > 0 && <p className="m-0 text-xs text-attn">{problems}</p>}
    </form>
    {confirming && (
      <ConfirmSend questions={questions} draft={current} count={replies.length} sending={sending}
        onBack={backToQuestions} onSend={() => send(replies)} />
    )}
    </>
  )
}

/** S4's end: Simon says the follow-up questions are done, or asks one more (A7). */
function FollowUpsDone({ plan, onClose, onSent }: { plan: PlanState; onClose: () => void; onSent: () => void }) {
  const [asking, setAsking] = useState(false)
  const [question, setQuestion] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [result, setResult] = useState<SendResult | null>(null)
  const [seen, setSeen] = useState(plan.revision) // R24, as for the questions.
  if (result && !('error' in result)) return <Done result={result} onClose={onClose} />

  const send = async (item: PlanReplyItem) => {
    if (plan.revision !== seen) {
      setError(PlanChanged)
      setSeen(plan.revision)
      return
    }
    setSending(true)
    setError(null)
    const sent = await sendReplies(plan.id, seen, [item])
    setSending(false)
    if ('error' in sent) setError(sent.error)
    else {
      setResult(sent)
      onSent()
    }
  }

  return (
    <form aria-label="Are the follow-up questions done?" onSubmit={(e) => e.preventDefault()}
      className="flex flex-col gap-4 rounded-xl border border-line bg-surface p-6">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <p className="m-0 text-[13px] text-muted">{plan.idea}</p>
        <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
      </div>
      <h3 className="m-0 text-[17px] font-semibold">Are the follow-up questions done?</h3>
      {!asking ? (
        <div className="flex flex-wrap gap-2">
          <button type="button" className={primary} disabled={sending} onClick={() => send({ kind: 'followUpsDone', target: plan.waitingFor!.step, text: null })}>
            Yes, they are done
          </button>
          <button type="button" className={secondary} onClick={() => setAsking(true)}>Ask one more question</button>
        </div>
      ) : (
        <>
          <label htmlFor="plan-more" className="text-[13px] text-muted">The question you want asked</label>
          <textarea id="plan-more" rows={3} value={question} onChange={(e) => setQuestion(e.target.value)} className={field} />
          <button type="button" className={primary} disabled={sending || question.trim() === ''} onClick={() => {
            const problem = problemOf('the question', { kind: 'answer', text: question })
            if (problem) setError(problem)
            else send({ kind: 'moreFollowUps', target: plan.waitingFor!.step, text: question })
          }}>
            Send the question to the planner
          </button>
        </>
      )}
      {error && <p role="alert" className="m-0 text-[13px] text-attn">{error}</p>}
    </form>
  )
}

/** "Send your answers to the planner?" (F2–F7): counts only, never the agent's text; only its Send button sends. */
function ConfirmSend({ questions, draft, count, sending, onBack, onSend }: {
  questions: ReturnType<typeof questionsToAnswer>; draft: Draft; count: number; sending: boolean; onBack: () => void; onSend: () => void
}) {
  const box = useRef<HTMLDivElement>(null)
  const back = useRef<HTMLButtonElement>(null)
  // A press that starts inside and ends outside is not an outside click (F12).
  const pressedOutside = useRef(false)
  useEffect(() => back.current?.focus(), [])
  // Keys reach it wherever focus is while it is open (F11); never while sending (F12, in onBack).
  useEffect(() => {
    const keys = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault()
        onBack()
      } else if (event.key === 'Tab') {
        // Tab stays inside (F7).
        const buttons = [...(box.current?.querySelectorAll<HTMLButtonElement>('button:not([disabled])') ?? [])]
        const at = buttons.indexOf(document.activeElement as HTMLButtonElement)
        event.preventDefault()
        const next = at < 0 ? (event.shiftKey ? buttons.length - 1 : 0) : (at + (event.shiftKey ? buttons.length - 1 : 1)) % buttons.length
        buttons[next]?.focus()
      }
    }
    document.addEventListener('keydown', keys)
    return () => document.removeEventListener('keydown', keys)
  }, [onBack])
  const open = countsOf(questions, draft).open
  return (
    <div data-testid="send-confirm-backdrop" className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-6"
      onMouseDown={(event) => { pressedOutside.current = event.target === event.currentTarget }}
      onClick={(event) => { if (event.target === event.currentTarget && pressedOutside.current) onBack() }}>
      <div ref={box} role="dialog" aria-modal="true" aria-labelledby="send-confirm-title" tabIndex={-1}
        className="flex w-full max-w-[460px] flex-col gap-3 rounded-xl border border-line bg-surface p-6">
        <h3 id="send-confirm-title" className="m-0 text-[17px] font-semibold">Send your answers to the planner?</h3>
        <p className={`m-0 text-[14px] ${open > 0 ? 'text-attn' : ''}`}>
          {open === 0 ? 'Every question has an answer.' : `${open} ${open === 1 ? 'question is' : 'questions are'} not answered yet.`}
        </p>
        <p className="m-0 text-[13px] text-muted">{progressOf(questions, draft, 'not answered yet')}, of {questions.length}</p>
        <div className="mt-2 flex flex-wrap justify-end gap-2">
          <button ref={back} type="button" className={secondary} disabled={sending} onClick={onBack}>Back to the questions</button>
          <button type="button" className={primary} disabled={sending} onClick={onSend}>
            {sending ? 'Sending…' : `Send ${count} ${count === 1 ? 'answer' : 'answers'}`}
          </button>
        </div>
      </div>
    </div>
  )
}

function Done({ result, onClose }: { result: Exclude<SendResult, { error: string }>; onClose: () => void }) {
  return (
    <section aria-label="Answers sent" className="flex flex-col items-start gap-3 rounded-xl border border-line bg-surface p-6">
      <p role="status" className="m-0 text-[15px]">
        {result.notice === 'plannerEnded' || result.notice === 'plannerUnknown'
          ? result.message
          : result.notice === 'waiting'
            ? 'Saved. The planner is told once it finishes what it is doing.' // Not told yet (R17).
            : 'Sent. The planner is reading your answers.'}
      </p>
      <button type="button" className={secondary} onClick={onClose}>Back to plans</button>
    </section>
  )
}
