// The Plan tab's requests and answers, in one place so they can be aligned with the backend (#168, #170) when it
// lands. The plan itself is plan.json as docs/contracts/plan-state.md and plan-state.schema.json define it; the
// backend checks it against that schema before sending it (PSEC-05).

export type StepStatus = 'notStarted' | 'working' | 'waitingForSimon' | 'done' | 'notApplicable'
export type PlannerAgent = 'claudeCode' | 'codex'

/** What a plan waits for from Simon (plan-state.md, `waitingFor`). */
export type WaitingFor =
  | { kind: 'answers' | 'followUpsDone'; step: string; approval: null; outputs: [] }
  | { kind: 'approval'; step: string; approval: string; outputs: string[] }

export interface PlanQuestion {
  id: string
  step: 'S3' | 'S4'
  text: string
  status: 'open' | 'answered' | 'later' | 'notApplicable'
}

/** The parts of plan.json the Plan tab reads; the file holds more (questions in full, outputs). */
export interface PlanState {
  schemaVersion: 1
  id: string
  revision: number
  updatedAt: string
  idea: string
  repository: { path: string | null; name: string | null; isNew: boolean }
  planner: { agent: PlannerAgent; terminal: string | null }
  workflow: { name: string; version: number }
  steps: { id: string; status: StepStatus; notApplicableReason: string | null; decidedBy: 'simon' | 'planner' | null }[]
  waitingFor: WaitingFor | null
  questions: PlanQuestion[]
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
  plan: PlanState
  workflow: WorkflowSummary | null
  unreadable?: boolean
}

/** GET /api/plans answers 200 with this. */
export interface PlansResponse {
  plans: PlanEntry[]
}

/**
 * POST /api/plans (PIX-01): the idea, and either an existing folder (`path`, `isNew: false`) or a new repository's
 * `owner/name` (`isNew: true`). Any 2xx answer means it started; an error status carries `{ error }`.
 */
export interface StartPlanRequest {
  idea: string
  repository: { path: string; name: null; isNew: false } | { path: null; name: string; isNew: true }
  agent: PlannerAgent
}

/** The longest idea plan.json accepts (plan-state.schema.json, `idea.maxLength`). */
export const IdeaMaxLength = 4000
/** A new repository's name as plan.json records it (plan-state.schema.json, `repository.name`). */
export const RepositoryNamePattern = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/

/** Why the plans could not be read: the session was refused, or another failure with its status, if any. */
export type ReadFailure = { kind: 'notSignedIn' } | { kind: 'signedOut' } | { kind: 'failed'; status: number | null }

/** A Start not answered by then is given up, so the form can be closed. Starting a planner takes a few seconds. */
const StartTimeoutMs = 20_000

/** A read not answered by then is given up, so the refresh that waits for it goes on. */
const ReadTimeoutMs = 10_000

/** The plans, or why they could not be read: an empty list then says nothing about which exist. */
export async function readPlans(): Promise<{ plans: PlanEntry[] } | { failure: ReadFailure }> {
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), ReadTimeoutMs)
  try {
    const response = await fetch('/api/plans', { credentials: 'same-origin', cache: 'no-store', signal: controller.signal })
    if (response.status === 401) return { failure: { kind: 'signedOut' } }
    if (!response.ok) return { failure: { kind: 'failed', status: response.status } }
    const body = (await response.json()) as Partial<PlansResponse> | null
    return Array.isArray(body?.plans) ? { plans: body.plans } : { failure: { kind: 'failed', status: null } }
  } catch {
    return { failure: { kind: 'failed', status: null } } // Not reachable, too slow, or not JSON.
  } finally {
    clearTimeout(timeout)
  }
}

/**
 * Starts a plan, or says why Switchboard did not. Any 2xx answer means it started, whatever its body: the list shows
 * the new plan on its next read, and a misread body must never invite a second start.
 */
export async function startPlan(request: StartPlanRequest): Promise<{ started: true } | { error: string }> {
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), StartTimeoutMs)
  let response: Response
  try {
    response = await fetch('/api/plans', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
      credentials: 'same-origin',
      signal: controller.signal,
    })
  } catch {
    // Given up: the plan may have started all the same, so Simon checks before trying again.
    if (controller.signal.aborted) return { error: 'Switchboard did not answer. Check the list before starting again.' }
    return { error: 'Could not reach Switchboard.' }
  } finally {
    clearTimeout(timeout)
  }
  return response.ok ? { started: true } : { error: await reason(response) }
}

/** The reason in Switchboard's error answer, or the status when it gave none. */
async function reason(response: Response): Promise<string> {
  try {
    const body = (await response.json()) as { error?: unknown }
    if (typeof body.error === 'string') return body.error
  } catch {
    // No JSON reason: fall back to the status.
  }
  return `Switchboard refused the request (${response.status}).`
}
