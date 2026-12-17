import type { PlanQuestion, PlanReplyItem, PlanState } from './api'

// The answer form's rules (#173, #171; rules A2–A5, A8 and boundary 3): which questions it asks, the draft kept on
// this computer until it is sent, and the checks Switchboard makes, with its sentences, before anything is sent.

export const TextMaxLength = 4000 // plan-reply.schema.json, text.maxLength

/** What Simon gave for one question so far. */
export type DraftAnswer = { kind: 'answer' | 'notApplicable'; text: string } | { kind: 'later' }

export type Draft = Record<string, DraftAnswer>

/**
 * The questions the plan waits for answers to: those of its waiting step still open or left for later. plan.json is
 * written by an agent, so a question without a text id and text is left out, and so is any option that is not text (R11).
 */
export function questionsToAnswer(plan: PlanState, sent: readonly string[] = []): PlanQuestion[] {
  const waiting = plan.waitingFor
  if (waiting?.kind !== 'answers') return []
  return plan.questions
    .filter((q) => q.step === waiting.step && (q.status === 'open' || q.status === 'later'))
    .filter((q) => typeof q.id === 'string' && typeof q.text === 'string' && !sent.includes(q.id)) // Saved already: never again (R13).
    .map((q) => ({ ...q, options: Array.isArray(q.options) ? q.options.filter((o): o is string => typeof o === 'string') : [] }))
}

/** Why a draft answer cannot be sent, in Switchboard's words, or null. */
export function problemOf(id: string, answer: DraftAnswer): string | null {
  if (answer.kind === 'later') return null
  const text = answer.text
  if (text.trim() === '') return answer.kind === 'answer' ? null : `Say why ${id} does not apply.`
  if (text.length > TextMaxLength) return `Keep the answer to ${id} to 4,000 characters.`
  // Line breaks and tabs are text; any other control character is not (as Switchboard checks).
  if (/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/.test(text)) return `Remove the control characters from the answer to ${id}.`
  return null
}

/** The replies to send: one per question with an answer, in the plan's order. An empty answer is not sent. */
export function repliesOf(questions: PlanQuestion[], draft: Draft): PlanReplyItem[] {
  return questions.flatMap((q): PlanReplyItem[] => {
    const given = draft[q.id]
    if (!given) return []
    if (given.kind === 'later') return q.status === 'later' ? [] : [{ kind: 'later', target: q.id, text: null }]
    return given.text.trim() === '' ? [] : [{ kind: given.kind, target: q.id, text: given.text }]
  })
}

/** "1 answered · 1 not applicable · 1 later · 1 open", leaving out the kinds there are none of. */
export type Given = 'answered' | 'notApplicable' | 'later' | 'open'

/**
 * What Simon gave one question in this form: an answer, a reason it does not apply, later, or nothing yet ("open").
 * Only the draft counts, never the plan's own status, so the counts add up with what Send sends (F8).
 */
export function givenOf(question: PlanQuestion, draft: Draft): Given {
  // One source: what Send would send for this question (F8, audit after review round 2).
  const [reply] = repliesOf([question], draft)
  if (!reply) return 'open'
  return reply.kind === 'answer' ? 'answered' : reply.kind === 'notApplicable' ? 'notApplicable' : 'later'
}

export function countsOf(questions: PlanQuestion[], draft: Draft): Record<Given, number> {
  const count: Record<Given, number> = { answered: 0, notApplicable: 0, later: 0, open: 0 }
  for (const q of questions) count[givenOf(q, draft)]++
  return count
}

/** "1 answered · 1 later · 2 open", leaving out what is zero; `open` names the questions with nothing yet. */
export function progressOf(questions: PlanQuestion[], draft: Draft, open = 'open'): string {
  const count = countsOf(questions, draft)
  return ([
    [count.answered, 'answered'], [count.notApplicable, 'not applicable'], [count.later, 'later'], [count.open, open],
  ] as const).filter(([n]) => n !== 0).map(([n, label]) => `${n} ${label}`).join(' · ')
}

const key = (planId: string) => `switchboard.plan-answers.${planId}`

/**
 * The draft kept for this plan, with only the questions still asked (A8: one answered meanwhile is dropped), and the
 * revision Simon wrote it for (R24), or null when none is kept.
 */
export function loadDraft(planId: string, questions: PlanQuestion[]): { revision: number | null; answers: Draft } {
  let stored: unknown
  try {
    stored = JSON.parse(localStorage.getItem(key(planId)) ?? 'null')
  } catch {
    return { revision: null, answers: {} }
  }
  if (typeof stored !== 'object' || stored === null) return { revision: null, answers: {} }
  const { revision, answers } = stored as { revision?: unknown; answers?: unknown }
  if (typeof answers !== 'object' || answers === null) return { revision: null, answers: {} }
  const asked = new Set(questions.map((q) => q.id))
  const draft: Draft = {}
  for (const [id, value] of Object.entries(answers as Record<string, unknown>)) {
    if (!asked.has(id) || typeof value !== 'object' || value === null) continue
    const { kind, text } = value as { kind?: unknown; text?: unknown }
    if (kind === 'later') draft[id] = { kind }
    else if ((kind === 'answer' || kind === 'notApplicable') && typeof text === 'string') draft[id] = { kind, text: text.slice(0, TextMaxLength + 1) }
  }
  return { revision: Number.isSafeInteger(revision) ? (revision as number) : null, answers: draft }
}

export function saveDraft(planId: string, revision: number, draft: Draft) {
  try {
    if (Object.keys(draft).length === 0) localStorage.removeItem(key(planId))
    else localStorage.setItem(key(planId), JSON.stringify({ revision, answers: draft }))
  } catch {
    // Storage full or refused: the draft stays on the page only.
  }
}

export function clearDraft(planId: string) {
  try {
    localStorage.removeItem(key(planId))
  } catch {
    // Nothing kept.
  }
}

/** Said when the plan changed since Simon wrote his answers: he checks them before they are sent (R24). */
export const PlanChanged = 'The planner changed the plan since you wrote these answers. Check them, then send again.'
