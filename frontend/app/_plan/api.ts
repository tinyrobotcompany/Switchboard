import { refusalText } from '../_overview/refusal'
// The Plan tab's requests and answers, in one place so they can be aligned with the backend (#168, #170) when it
// lands. The plan itself is plan.json as docs/contracts/plan-state.md and plan-state.schema.json define it; the
// backend checks it against that schema before sending it (PSEC-05).

export type StepStatus = 'notStarted' | 'working' | 'waitingForSimon' | 'done' | 'notApplicable'
export type PlannerAgent = 'claudeCode' | 'codex'

/** What a plan waits for from Simon (plan-state.md, `waitingFor`). */
export type WaitingFor =
  | { kind: 'answers' | 'followUpsDone'; step: string; approval: null; outputs: [] }
  | { kind: 'approval'; step: string; approval: string; approvalRevision?: number; outputs: string[] }

export interface PlanQuestion {
  id: string
  step: 'S3' | 'S4' | 'S8'
  text: string
  status: 'open' | 'answered' | 'later' | 'notApplicable'
  /** At most 6 likely answers the planner offers (plan-state.md); read with care, the form only shows them. */
  options?: string[]
}

/** An output a step produced (plan-state.md, `outputs[]`): the Plan tab reads which kind each one is. */
export interface PlanOutput {
  pullRequest?: string | null
  step?: string
  id: string
  kind: string
  title?: string
}

/** The parts of plan.json the Plan tab reads; the file holds more (questions in full). */
export interface PlanState {
  schemaVersion: 1
  id: string
  revision: number
  updatedAt: string
  history?: { at: string }[]
  idea: string
  repository: { path: string | null; name: string | null; isNew: boolean }
  planner: { agent: PlannerAgent; terminal: string | null }
  workflow: { name: string; version: number }
  steps: { id: string; status: StepStatus; notApplicableReason: string | null; decidedBy: 'simon' | 'planner' | null }[]
  waitingFor: WaitingFor | null
  questions: PlanQuestion[]
  /** The outputs so far; read only to know which approvals the Plan tab can give (APU1). */
  outputs?: PlanOutput[]
}

/** The steps and approvals of the workflow version a plan follows, read from its copy (ADR-0014). */
export interface WorkflowSummary {
  name: string
  version: number
  steps: { id: string; name: string }[]
  approvals: { id: string; step: string; what: string }[]
}

/**
 * One plan in GET /api/plans: its state, and its workflow, or null when the workflow copy could not be read.
 * `unreadable` says plan.json is now invalid, too large or refused by the schema: `plan` is then the last good state
 * Switchboard read (plan-state.md). A plan never read successfully is not listed.
 */
export interface PlanEntry {
  startedAt?: string
  plan: PlanState
  workflow: WorkflowSummary | null
  unreadable?: boolean
  /** Questions (or S4), and approvals, with replies saved and not read by the planner yet (R13, APU9). */
  sent?: string[]
  /**
   * The planner Switchboard recorded for the plan (CP1): the terminal Simon connected, or the one Switchboard started it in,
   * even when it has ended; null for none. Missing from an older Switchboard, which means the same as null. Never what the
   * agent wrote in plan.json.
   */
  plannerTerminal?: string | null
  /** BA21: the plan's newest batch, summed up; null or missing when it has none. */
  batch?: BatchSummary | null
}

/** BA21: the newest batch of a plan, as its card sums it up. */
export interface BatchSummary { name: string; issues: number; counts: Partial<Record<BatchState, number>>; paused: string | null }

export type BatchState = 'waiting' | 'starting' | 'started' | 'skipped' | 'failed' | 'removed'

/** BA20: one batch as GET /api/plans/{id}/batches gives it, or a record that cannot be read. */
export type Batch =
  | { name: string; approvedAt: string; paused: { at: string; reason: string } | null; issues: { issue: number; title: string | null; state: BatchState; reason: string | null }[]; unreadable?: undefined }
  | { name: string; unreadable: true }

/** BA20: the plan's batches, newest first. */
export async function readBatches(planId: string): Promise<{ batches: Batch[] } | { error: string }> {
  try {
    const response = await fetch(`/api/plans/${encodeURIComponent(planId)}/batches`, { credentials: 'same-origin' })
    const body = (await response.json().catch(() => null)) as { batches?: unknown } | null
    return response.ok && Array.isArray(body?.batches) ? { batches: body.batches as Batch[] } : { error: 'Could not read the batches.' }
  } catch {
    return { error: 'Could not read the batches.' }
  }
}

/** The board as the A6 picker needs it (BA4 to BA6): POST /api/factory/board, as the Factory tab reads it (FB18). */
export interface PickerBoard {
  repository: string
  truncated: boolean
  canStart: boolean
  inBatch: number[]
  items: { number: number; title: string; priority: string | null; status: string }[]
}

export async function readBoard(repository: string): Promise<{ board: PickerBoard } | { error: string }> {
  try {
    const response = await fetch('/api/factory/board', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ repo: repository }),
      credentials: 'same-origin',
    })
    const body = (await response.json().catch(() => null)) as (PickerBoard & { message?: unknown; error?: unknown }) | null
    if (!response.ok || body === null || !Array.isArray(body.items)) {
      const said = typeof body?.message === 'string' ? body.message : typeof body?.error === 'string' ? body.error : null
      return { error: said ?? "GitHub's answer could not be read. Try again." }
    }
    return { board: { ...body, inBatch: Array.isArray(body.inBatch) ? body.inBatch : [] } }
  } catch {
    return { error: 'Could not reach Switchboard. Try again.' }
  }
}

/**
 * A plan Switchboard started whose planner has not written plan.json yet (#197): listed so Start shows the plan at
 * once. From start.json, which Switchboard wrote from Simon's own request.
 */
export interface StartingPlan {
  id: string
  idea: string
  repository: { path: string; name: string | null; isNew: boolean }
  agent: PlannerAgent
  terminal: string
  startedAt: string
}

/** GET /api/plans answers 200 with this; a Switchboard before #197 sends no `starting`. */
export interface PlansResponse {
  folderExample?: string
  plans: PlanEntry[]
  starting?: StartingPlan[]
  /** Plans Simon archived (2026-12-16); a Switchboard before then sends none. */
  archived?: ArchivedPlan[]
}

/** An archived plan, as the Archived list shows it. */
export interface ArchivedPlan {
  id: string
  idea: string
  plannerTerminal?: string | null
}

/**
 * POST /api/plans (PIX-01, #170): the idea, and either an existing folder (`path`, `isNew: false`) or a new project:
 * the folder Switchboard creates for it (`path`, `isNew: true`) and, optionally, its GitHub `owner/name` (#197). Any
 * 2xx answer means it started; an error status carries `{ error }`.
 */
export interface StartPlanRequest {
  idea: string
  repository: { path: string; name: null; isNew: false } | { path: string; name: string | null; isNew: true }
  agent: PlannerAgent
}

/** The longest idea plan.json accepts (plan-state.schema.json, `idea.maxLength`). */
export const IdeaMaxLength = 4000
/** A GitHub repository's name as plan.json records it (plan-state.schema.json, `repository.name`). */
export const RepositoryNamePattern = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/

/** Why the plans could not be read: the session was refused, or another failure with its status, if any. */
export type ReadFailure = { kind: 'notSignedIn' } | { kind: 'signedOut' } | { kind: 'failed'; status: number | null }

/** A Start not answered by then is given up, so the form can be closed. Starting a planner takes a few seconds. */
const StartTimeoutMs = 20_000

/** A read not answered by then is given up, so the refresh that waits for it goes on. */
const ReadTimeoutMs = 10_000

/** The plans, or why they could not be read: an empty list then says nothing about which exist. */
export async function readPlans(): Promise<{ folderExample?: string; plans: PlanEntry[]; starting: StartingPlan[]; archived: ArchivedPlan[] } | { failure: ReadFailure }> {
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), ReadTimeoutMs)
  try {
    const response = await fetch('/api/plans', { credentials: 'same-origin', cache: 'no-store', signal: controller.signal })
    if (response.status === 401) return { failure: { kind: 'signedOut' } }
    if (!response.ok) return { failure: { kind: 'failed', status: response.status } }
    const body = (await response.json()) as Partial<PlansResponse> | null
    // Untrusted until checked: one entry of another shape makes the whole list unreadable, never half shown.
    const starting = body?.starting ?? []
    const archived = body?.archived ?? []
    return Array.isArray(body?.plans) && body.plans.every(isPlanEntry) && Array.isArray(starting) && starting.every(isStartingPlan)
      && listOf(archived, ['id', 'idea']) && archived.every((plan) => plan.plannerTerminal === undefined || isStringOrNull(plan.plannerTerminal))
      ? { plans: body.plans, starting, archived, folderExample: isString(body.folderExample) && body.folderExample.startsWith('/') ? body.folderExample : undefined }
      : { failure: { kind: 'failed', status: null } }
  } catch {
    return { failure: { kind: 'failed', status: null } } // Not reachable, too slow, or not JSON.
  } finally {
    clearTimeout(timeout)
  }
}

/**
 * Starts a plan, or says why Switchboard did not. Any 2xx answer means it started, whatever its body: a misread body
 * must never invite a second start. The list shows the new plan as starting until its planner writes plan.json (#197),
 * and Switchboard refuses a second start in the same folder meanwhile (#170, option A).
 */
export async function startPlan(request: StartPlanRequest): Promise<{ started: true } | { error: string }> {
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), StartTimeoutMs)
  try {
    const response = await fetch('/api/plans', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
      credentials: 'same-origin',
      signal: controller.signal,
    })
    // The timeout covers the whole answer, the refusal's reason included.
    return response.ok ? { started: true } : { error: await reason(response) }
  } catch {
    // Given up: the plan may have started all the same, so Simon checks before trying again.
    if (controller.signal.aborted) return { error: 'Switchboard did not answer. The plan may still be starting: look in Sessions for its planner before starting again.' }
    return { error: 'Could not reach Switchboard.' }
  } finally {
    clearTimeout(timeout)
  }
}

/** The reason in Switchboard's error answer, or a plain sentence for its status when it gave none. A stalled body is left to the caller's timeout. */
async function reason(response: Response): Promise<string> {
  let body: { error?: unknown } | null
  try {
    body = (await response.json()) as { error?: unknown } | null
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    body = null // No JSON reason: fall back to the status.
  }
  return typeof body?.error === 'string' ? body.error : refusalText(response.status, 'start the plan')
}

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)

const StepStatuses = ['notStarted', 'working', 'waitingForSimon', 'done', 'notApplicable']
const QuestionStatuses = ['open', 'answered', 'later', 'notApplicable']
const isString = (value: unknown): value is string => typeof value === 'string'
const isStringOrNull = (value: unknown) => value === null || isString(value)
/** A list whose every item is an object with these string fields. */
const listOf = (value: unknown, fields: string[]) =>
  Array.isArray(value) && value.every((item) => isObject(item) && fields.every((field) => isString(item[field])))

/**
 * Whether an entry has every field the Plan tab reads, of the type it reads it as (progress.ts, PlanList.tsx): the
 * schema check and masking are the server's job (#168), this only keeps the page from reading what is not there.
 */
function isPlanEntry(value: unknown): value is PlanEntry {
  if (!isObject(value) || !isObject(value.plan)) return false
  const { plan, workflow, unreadable, sent } = value
  const repository = plan.repository
  const waiting = plan.waitingFor
  const repositoryOk = isObject(repository) && isStringOrNull(repository.name) && isStringOrNull(repository.path) && typeof repository.isNew === 'boolean'
  const waitingOk = waiting === null || (isObject(waiting) && isString(waiting.step) && (
    // An approval wait names its approval; the other waits name none and have no outputs (plan-state.md).
    waiting.kind === 'approval'
      ? isString(waiting.approval) && waiting.approval !== '' && Array.isArray(waiting.outputs) && waiting.outputs.every(isString)
      : ['answers', 'followUpsDone'].includes(waiting.kind as string) && waiting.approval === null && Array.isArray(waiting.outputs) && waiting.outputs.length === 0))
  const workflowOk = workflow === null
    || (isObject(workflow) && listOf(workflow.steps, ['id', 'name']) && listOf(workflow.approvals, ['id', 'step', 'what']))
  return isString(plan.id) && isString(plan.idea) && repositoryOk
    && listOf(plan.steps, ['id', 'status']) && (plan.steps as { status: string }[]).every((step) => StepStatuses.includes(step.status))
    && listOf(plan.questions, ['step', 'status']) && (plan.questions as { status: string }[]).every((q) => QuestionStatuses.includes(q.status))
    && waitingOk && workflowOk
    && (plan.outputs === undefined || listOf(plan.outputs, ['id', 'kind']))
    && (unreadable === undefined || typeof unreadable === 'boolean')
    && (sent === undefined || (Array.isArray(sent) && sent.every(isString)))
    && (value.plannerTerminal === undefined || isStringOrNull(value.plannerTerminal)) // CP1
}

/** Whether a starting plan has every field the Plan tab reads, of the type it reads it as. */
function isStartingPlan(value: unknown): value is StartingPlan {
  if (!isObject(value) || !isObject(value.repository)) return false
  const { repository } = value
  return isString(value.id) && isString(value.idea) && isString(value.terminal) && isString(value.startedAt)
    && (value.agent === 'claudeCode' || value.agent === 'codex')
    && isString(repository.path) && isStringOrNull(repository.name) && typeof repository.isNew === 'boolean'
}

/** One reply from the Plan tab (contract "Replies"): answers, and a decision on an approval (APU7, APU8). */
export interface PlanReplyItem {
  kind: 'answer' | 'later' | 'notApplicable' | 'followUpsDone' | 'moreFollowUps' | 'approve' | 'requestChanges' | 'comment'
  part?: { output: string; id: string } | null
  target: string
  text: string | null
}

/** What became of a send: told the planner now, once it waits, or saved for a planner that has ended. */
export type SendResult = { notice: 'sent' | 'waiting' } | { notice: 'plannerEnded' | 'plannerUnknown'; message: string } | { error: string }

/** POST /api/plans/{id}/replies (#171): every reply at once, for the revision Simon saw. */
export function sendReplies(planId: string, revision: number, replies: PlanReplyItem[]): Promise<SendResult> {
  return postReplies(planId, revision, replies, 'send the answers', 'Could not reach Switchboard. Your answers are kept: try again.')
}

/** One decision on an approval (APU7, APU8), for the revision of the review Simon was shown (APU13). */
export function sendDecision(planId: string, revision: number, reply: PlanReplyItem): Promise<SendResult> {
  return postReplies(planId, revision, [reply], 'send the decision', 'Could not reach Switchboard. Nothing was sent: try again.')
}

/** BA10, BA15: approves A6 with the issues in Simon's order, for the revision the picker was opened at. */
export function approveBatch(planId: string, revision: number, issues: number[]): Promise<SendResult> {
  return post(`/api/plans/${encodeURIComponent(planId)}/batch`, { revision, issues }, 'approve A6', 'Could not reach Switchboard. Nothing was sent: try again.')
}

function postReplies(planId: string, revision: number, replies: PlanReplyItem[], what: string, unreachable: string): Promise<SendResult> {
  return post(`/api/plans/${encodeURIComponent(planId)}/replies`, { revision, replies }, what, unreachable)
}

async function post(url: string, payload: unknown, what: string, unreachable: string): Promise<SendResult> {
  try {
    const response = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
      credentials: 'same-origin',
    })
    if (!response.ok) return { error: await reasonFor(response, what) }
    const body = (await response.json().catch(() => null)) as { notice?: unknown; message?: unknown } | null
    if (body?.notice === 'plannerEnded') {
      return { notice: 'plannerEnded', message: typeof body.message === 'string' ? body.message : 'Saved. Its planner has ended: start it again to read them.' }
    }
    if (body?.notice === 'plannerUnknown') { // CP7
      return { notice: 'plannerUnknown', message: typeof body.message === 'string' ? body.message : "Saved. Switchboard does not know this plan's planner: connect it from the plan's card." }
    }
    return { notice: body?.notice === 'waiting' ? 'waiting' : 'sent' }
  } catch {
    return { error: unreachable }
  }
}

/** A stack review as the Plan tab shows it (stack-review.schema.json); every string is shown as text (APU5). */
export interface StackReview {
  standard: { file: string; section: string; readAt: string }
  layers: {
    id: string
    label: string
    standard: string
    proposal: 'keep' | 'change' | 'notApplicable'
    choice: string | null
    reason: string
    basedOn: string[]
    alternatives: { name: string; for: string; against: string }[]
    adr: string | null
  }[]
  facts: { layer: string; fact: string; source: string; checkedAt: string }[]
  standardChanges: { layer: string; proposal: string }[]
}

/** The review, and the plan revision the server read it at, which a decision on it is sent for (APB20, APU13). */
export interface Prd { markdown: string; parts: { id: string; label: string }[] }
export interface Decisions extends Prd {
  decisions: { file: string; title: string; markdown: string }[]
  pullRequest: string | null
}
export type ReviewRead = { output: { id: string; title: string }; revision: number; review: StackReview | Prd | Decisions } | { error: string }

/** GET /api/plans/{id}/outputs/{output} (APB1, APU2): the review, or the server's sentence as it is. */
export async function readStackReview(planId: string, outputId: string, prd = false, existing?: boolean): Promise<ReviewRead> {
  const backlog = outputId === 'backlog'
  try {
    const response = await fetch(`/api/plans/${encodeURIComponent(planId)}/outputs/${encodeURIComponent(outputId)}`, { credentials: 'same-origin' })
    if (!response.ok) return { error: await reasonFor(response, existing !== undefined ? 'read the decisions' : backlog ? 'read the backlog' : prd ? 'read the PRD' : 'read the stack review') }
    const body = (await response.json().catch(() => null)) as unknown
    if (existing !== undefined) {
      const bad = { error: 'These architecture decisions could not be read.' }
      if (!isObject(body) || !isObject(body.output) || body.output.id !== outputId || body.output.kind !== 'files'
        || !isString(body.output.title) || !listOf(body.output.parts, ['id','label'])
        || typeof body.revision !== 'number' || !Number.isSafeInteger(body.revision)
        || !isObject(body.review) || !isString(body.review.index) || !body.review.index.trim()
        || !listOf(body.review.decisions,['file','title','markdown'])) return bad
      const {pullRequest} = body.output
      if (existing ? !isString(pullRequest) || !/^https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/pull\/[1-9]\d*$/.test(pullRequest) : pullRequest !== null) return bad
      const parts = body.output.parts as Prd['parts']
      const decisions = body.review.decisions as Decisions['decisions']
      if (parts.length !== decisions.length || decisions.some((item,i) => !item.markdown.trim() || parts[i].id !== 'ADR-'+item.file.slice(0,4))) return bad
      return { output: { id: outputId, title: body.output.title }, revision: body.revision,
        review: { markdown: body.review.index, decisions, parts, pullRequest: pullRequest as string | null } }
    }
    if (prd || backlog) {
      if (!isObject(body) || !isObject(body.output) || body.output.id !== outputId || body.output.kind !== (backlog ? 'backlog' : 'document')
        || !isString(body.output.title) || !listOf(body.output.parts, ['id', 'label'])
        || typeof body.revision !== 'number' || !Number.isSafeInteger(body.revision) || !isString(body.review) || !body.review.trim()) {
        return { error: backlog ? 'This backlog could not be read.' : 'This PRD could not be read.' }
      }
      return { output: { id: outputId, title: body.output.title }, revision: body.revision,
        review: { markdown: body.review, parts: body.output.parts as Prd['parts'] } }
    }
    // The server checked it against its schema; this only keeps the page from reading what is not there.
    if (!isObject(body) || !isObject(body.output) || !isString(body.output.id) || !isString(body.output.title)
      || typeof body.revision !== 'number' || !Number.isSafeInteger(body.revision) || !isStackReview(body.review)) {
      return { error: 'This stack review could not be read.' }
    }
    return { output: { id: body.output.id, title: body.output.title }, revision: body.revision, review: body.review }
  } catch {
    return { error: 'Could not reach Switchboard. Try again.' }
  }
}

const Proposals = ['keep', 'change', 'notApplicable']

function isStackReview(value: unknown): value is StackReview {
  if (!isObject(value) || !isObject(value.standard)) return false
  const { standard, layers } = value
  return isString(standard.file) && isString(standard.section) && isString(standard.readAt)
    && listOf(layers, ['id', 'label', 'standard', 'reason'])
    && (layers as Record<string, unknown>[]).every((layer) => Proposals.includes(layer.proposal as string)
      && isStringOrNull(layer.choice) && isStringOrNull(layer.adr)
      && Array.isArray(layer.basedOn) && layer.basedOn.every(isString)
      && listOf(layer.alternatives, ['name', 'for', 'against']))
    && listOf(value.facts, ['layer', 'fact', 'source', 'checkedAt'])
    && listOf(value.standardChanges, ['layer', 'proposal'])
}

/** Archive, restore or delete a plan (Simon, 2026-12-16): done, or why not. */
export async function changePlan(url: string, method: 'POST' | 'DELETE', what: string): Promise<{ done: true } | { error: string }> {
  try {
    const response = await fetch(url, { method, credentials: 'same-origin' })
    return response.ok ? { done: true } : { error: await reasonFor(response, what) }
  } catch {
    return { error: 'Could not reach Switchboard.' }
  }
}

async function reasonFor(response: Response, what: string): Promise<string> {
  const body = (await response.json().catch(() => null)) as { error?: unknown } | null
  return typeof body?.error === 'string' ? body.error : refusalText(response.status, what)
}

/** POST /api/plans/{id}/planner (CP4): records the running terminal Simon chose as the plan's planner, or says why not. */
export async function connectPlanner(planId: string, terminal: string): Promise<{ done: true } | { error: string }> {
  try {
    const response = await fetch(`/api/plans/${encodeURIComponent(planId)}/planner`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ terminal }),
      credentials: 'same-origin',
    })
    return response.ok ? { done: true } : { error: await reasonFor(response, 'connect the planner') }
  } catch {
    return { error: "Could not reach Switchboard. Try again." }
  }
}
