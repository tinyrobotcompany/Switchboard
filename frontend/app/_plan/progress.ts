import { questionsToAnswer } from './answers'
import type { BatchSummary, PlanEntry, StepStatus, WorkflowSummary } from './api'
import { isRepositoryName } from '../_factory/names'

// Where a plan stands, as the plan list shows it (PUI-01, PUI-02, WF-07).

export interface StepMark {
  id: string
  /** The step's name from the workflow copy, or null when that copy could not be read. */
  name: string | null
  status: StepStatus
  current: boolean
}

/** What the plan list says a plan is doing. Only `waiting` needs Simon. */
export type Standing =
  // `where`: where Simon acts on it, until the Plan tab can (#173, #171): no status without an action (#197, B3).
  // `here`: Simon acts on it in the Plan tab (answers, the end of the follow-ups: #173, #171; an approval with a stack
  // review: APU1). `review`: the approval and the output the tab shows for it.
  // `batch`: A6 is given here by choosing the issues to build (BA1).
  | { kind: 'waiting'; label: string; detail: string | null; where: string; here: boolean; setupPr?: string; review?: { approval: string; output: string }; batch?: true }
  | { kind: 'building' }
  | { kind: 'working' }
  | { kind: 'paused'; approvedPrd: boolean; approvedDecisions?: boolean; setupComplete?: boolean; backlogComplete?: boolean }
  | { kind: 'done' }
  | { kind: 'unreadable' }

export interface PlanSummary {
  updatedAt: string
  startedAt?: string
  id: string
  idea: string
  /** `name`: the plan's repository as `owner/name`, from `plan.repository.name` alone, or null (OIF1). */
  repository: { label: string; path: string | null; isNew: boolean; name: string | null }
  /** OIF2: its card offers Open in Factory: readable, named, and S10 done. */
  inFactory: boolean
  steps: StepMark[]
  current: StepMark | null
  state: Standing
  /** plan.json can no longer be read; the rest is its last good state. */
  unreadable: boolean
  /** The next approval the plan will wait for, when it is not waiting at one now (WF-07); null when none is left. */
  nextApproval: { id: string; what: string } | null
  /** The planner Switchboard recorded (CP1), or null: the card leads there, never to what plan.json names (CP5). */
  planner: string | null
  /** The terminal the agent wrote in plan.json: only listed first when Simon connects its planner, never chosen (CP3). */
  named: string | null
  /** What Simon sent and the planner has not read yet, said on the card; and whether anything is left to answer here (R13). */
  sent: { count: number; text: string } | null
  offered: boolean
  /** BA21: the plan's newest batch, or null. */
  batch: BatchSummary | null
}

/** S11 and S12 are the Build view's steps (PRD §5.1, PUI-03). */
const BuildSteps = new Set(['S11', 'S12'])

export function summarise({ plan, workflow, startedAt, unreadable = false, sent = [], plannerTerminal = null, batch = null }: PlanEntry): PlanSummary {
  // An approval closes its step, so the next one is the first whose step is not finished. The history cannot say:
  // it may hold only the latest entries.
  const finished = new Set(plan.steps.filter((s) => s.status === 'done' || s.status === 'notApplicable').map((s) => s.id))
  const next = plan.waitingFor || !finished.has('S5') ? undefined : workflow?.approvals.find((a) => !finished.has(a.step))
  const names = new Map(workflow?.steps.map((step) => [step.id, step.name]))
  const approvedDecisions = finished.has('S7') && plan.steps.some(s => s.id === 'S8' && s.status === 'notStarted')
  const setupComplete = plan.steps.some(s => s.id === 'S8' && s.status === 'done')
    && plan.steps.some(s => s.id === 'S9' && s.status === 'notStarted')
  const backlogComplete = plan.steps.some(s => s.id === 'S9' && s.status === 'done')
    && plan.steps.some(s => s.id === 'S10' && s.status === 'notStarted')
  const stopped = !plan.waitingFor && (backlogComplete || setupComplete || approvedDecisions || (finished.has('S6') && plan.steps.some(s => s.id === 'S7' && s.status === 'notStarted')))
  const currentId = stopped ? null : currentStepId(plan)
  const steps = plan.steps.map((step) => ({ id: step.id, name: names.get(step.id) ?? null, status: step.status, current: step.id === currentId }))
  const current = steps.find((step) => step.current) ?? null
  return {
    id: plan.id,
    updatedAt: plan.updatedAt,
    startedAt,
    idea: plan.idea,
    repository: {
      label: plan.repository.name ?? plan.repository.path ?? 'Repository not named yet',
      path: plan.repository.name === null ? null : plan.repository.path,
      isNew: plan.repository.isNew,
      name: isRepositoryName(plan.repository.name) ? plan.repository.name : null,
    },
    inFactory: !unreadable && isRepositoryName(plan.repository.name) && plan.steps.some((s) => s.id === 'S10' && s.status === 'done'),
    unreadable,
    nextApproval: next ? { id: next.id, what: instruction(next.what) } : null,
    planner: plannerTerminal,
    batch,
    named: plan.planner?.terminal ?? null,
    ...sentOf(plan, sent),
    steps,
    current,
    // A plan whose file cannot be read takes no reply, so it does not wait for Simon whatever its last state said.
    state: unreadable ? { kind: 'unreadable' } : stopped ? { kind: 'paused', approvedPrd: true, approvedDecisions, setupComplete, backlogComplete } : stateOf({ plan, workflow, sent }, current),
  }
}

/**
 * BA1: the plan waits for A6 at S11 under workflow standard 4 or later, which lists A6 for S11, so A6 is given by
 * choosing the issues to build. Under any other workflow A6 stays as it was (BA2).
 */
export function approvesBatch(plan: PlanEntry['plan'], workflow: WorkflowSummary | null): boolean {
  const waiting = plan.waitingFor
  return workflow !== null && workflow.name === 'standard' && workflow.version >= 4
    && workflow.approvals.some((approval) => approval.id === 'A6' && approval.step === 'S11')
    && waiting?.kind === 'approval' && waiting.approval === 'A6' && waiting.step === 'S11'
    && plan.steps.some((step) => step.id === 'S11' && step.status === 'waitingForSimon')
}

/** Recorded copies keep their original wording. Translate only known legacy instructions. */
export function instruction(what: string) {
  const old = new Map([
    ['Simon approves the stack', 'Review the tech stack in the Plan tab and approve it or ask for changes'],
    ['Simon approves the PRD', 'Review the PRD'],
    ['Simon merges the PR', 'Merge the PR on GitHub'],
    ['Simon approves the backlog', 'Review the backlog'],
    ['Simon starts each agent and merges each PR', 'Start each agent in Switchboard and merge each PR on GitHub'],
    ['Simon approves each change', 'Review each change'],
  ])
  return old.get(what) ?? what
}

/** How many plans wait for Simon: those whose `waitingFor` is set (WF-07) and whose file can be read. */
export function countNeedingYou(entries: PlanEntry[]): number {
  return entries.filter((entry) => !entry.unreadable && entry.plan.waitingFor !== null && (!entry.sent?.length || sentOf(entry.plan, entry.sent).offered)).length
}

/** The step the plan waits on, else the one in progress, else the next to start; null once every step is behind it. */
function currentStepId(plan: PlanEntry['plan']): string | null {
  if (plan.waitingFor) return plan.waitingFor.step
  const active = plan.steps.find((step) => step.status === 'working' || step.status === 'waitingForSimon')
  return (active ?? plan.steps.find((step) => step.status === 'notStarted'))?.id ?? null
}

function setupLink(plan: PlanEntry['plan']): string | undefined {
  const wait = plan.waitingFor
  if (wait?.step !== 'S8' || wait.outputs.length !== 1 || wait.outputs[0] !== 'setup') return
  const output = plan.outputs?.find(item => item.id === 'setup')
  const link = output?.pullRequest
  if (output?.kind !== 'files' || output.step !== 'S8' || typeof link !== 'string') return
  const match = /^https:\/\/github\.com\/([\w.-]+\/[\w.-]+)\/pull\/[1-9][0-9]*$/.exec(link)
  if (!match || match[1].split('/').some(part => part === '.' || part === '..')) return
  if (match[1].toLowerCase() === plan.repository.name?.toLowerCase()) return link
}

function stateOf({ plan, workflow, sent }: PlanEntry, current: StepMark | null): Standing {
  const waiting = plan.waitingFor
  if (waiting?.kind === 'approval') {
    if (waiting.approval === 'A4') {
      const setupPr = setupLink(plan)
      return { kind: 'waiting', label: 'A4 · Repository setup', detail: null, here: false, setupPr,
        where: setupPr ? 'After merging on GitHub, ask the planner to verify the merge.' : 'Ask the planner to verify the setup PR link.' }
    }
    const what = workflow?.approvals.find((approval) => approval.id === waiting.approval)?.what ?? null
    if (waiting.approval === 'A6' && approvesBatch(plan, workflow)) {
      return isRepositoryName(plan.repository.name)
        ? { kind: 'waiting', label: 'Approval A6', detail: null, where: 'Choose the issues to build.', here: true, batch: true }
        : { kind: 'waiting', label: 'Approval A6', detail: null, where: 'This plan has no repository, so A6 cannot be given here.', here: false } // BA3
    }
    const output = reviewOutputOf(plan)
    return output === null
      ? { kind: 'waiting', label: `Approval ${waiting.approval}`, detail: what && instruction(what), where: 'This approval cannot be given here yet.', here: false }
      : { kind: 'waiting', label: `Approval ${waiting.approval}`, detail: null, where: waiting.approval === 'A5' && waiting.step === 'S9' ? 'Your turn: review the backlog' : waiting.approval === 'A3' ? 'Your turn: review the architecture decisions' : waiting.approval === 'A2' ? 'Your turn: review the PRD and approve it or ask for changes' : 'Your turn: review the tech stack and approve it or ask for changes', here: true, review: { approval: waiting.approval, output } }
  }
  if (waiting?.kind === 'answers') {
    const open = questionsToAnswer(plan, sent).length
    const noun = waiting.step === 'S4' ? 'follow-up question' : 'question'
    return { kind: 'waiting', label: 'Answer questions', detail: null, where: 'Your turn: answer ' + open + ' ' + noun + (open === 1 ? '' : 's'), here: true }
  }
  if (waiting?.kind === 'followUpsDone') {
    return { kind: 'waiting', label: 'Follow-ups done?', detail: null, where: 'Your turn: confirm you’re done or ask for more questions', here: true }
  }
  if (current === null) return { kind: 'done' }
  if (current.id === 'S6' && current.status === 'notStarted' && plan.steps.some(step => step.id === 'S5' && step.status === 'done')) return { kind: 'paused', approvedPrd: false }
  return BuildSteps.has(current.id) ? { kind: 'building' } : { kind: 'working' }
}

const statusWords: Record<StepStatus, string> = {
  notStarted: 'not started',
  working: 'in progress',
  waitingForSimon: 'waiting for you',
  done: 'done',
  notApplicable: 'not applicable',
}

/** "S6 PRD: waiting for you", for a screen reader; the bar itself is drawn in colour. */
export function describeStep(step: StepMark): string {
  return `${step.name ? `${step.id} ${step.name}` : step.id}: ${statusWords[step.status]}`
}

/** "S6 · PRD", or "S6" without the workflow copy. */
export function stepTitle(step: StepMark): string {
  return step.name ? `${step.id} · ${step.name}` : step.id
}

/** "1 needs you", "2 need you". */
export function needsYouText(count: number): string {
  return `${count} ${count === 1 ? 'needs' : 'need'} you`
}

/**
 * An approval must name exactly one supported output. A2 only accepts the S6 PRD.
 */
export function reviewOutputOf(plan: PlanEntry['plan']): string | null {
  const waiting = plan.waitingFor
  if (waiting?.kind !== 'approval' || waiting.outputs.length !== 1) return null
  if (waiting.approval === 'A4') return null
  const [only] = waiting.outputs
  if (waiting.approval === 'A5' && waiting.step === 'S9') {
    return only === 'backlog' && plan.outputs?.some(o => o.id === only && o.step === 'S9' && o.kind === 'backlog') ? only : null
  }
  if (waiting.approval === 'A3') {
    return waiting.step === 'S7' && only === 'adrs' && plan.outputs?.some(o => o.id === only && o.step === 'S7' && o.kind === 'files') ? only : null
  }
  if (waiting.approval === 'A2') {
    return waiting.step === 'S6' && only === 'prd' && plan.outputs?.some(o => o.id === only && o.step === 'S6' && o.kind === 'document') ? only : null
  }
  return plan.outputs?.some((output) => output.id === only && output.kind === 'stackReview') ? only : null
}

function sentOf(plan: PlanEntry['plan'], sent: string[]): Pick<PlanSummary, 'sent' | 'offered'> {
  const waiting = plan.waitingFor
  if (waiting?.kind === 'approval') {
    return sent.includes(waiting.approval) ? { sent: { count: 1, text: 'Decision sent. Waiting for the planner.' }, offered: false } : { sent: null, offered: true }
  }
  if (waiting?.kind === 'followUpsDone') {
    return sent.includes(waiting.step) ? { sent: { count: 1, text: 'Sent, waiting for the planner' }, offered: false } : { sent: null, offered: true }
  }
  const answers = sent.filter((id) => plan.questions.some((q) => q.id === id)).length
  return {
    sent: answers === 0 ? null : { count: answers, text: `${answers} ${answers === 1 ? 'answer' : 'answers'} sent, waiting for the planner` },
    offered: questionsToAnswer(plan, sent).length > 0,
  }
}
