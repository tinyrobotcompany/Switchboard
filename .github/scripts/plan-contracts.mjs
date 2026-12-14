// Rules of the Plan file contracts that a JSON Schema cannot express (SWB-085, docs/contracts/plan-state.md
// and board-copy.md). This is the reference the backend reader and the planner skills follow; each
// function returns a list of problems, empty when the file is sound.
export const LIMITS = { planFile: 1024 * 1024, outputFile: 1024 * 1024, boardFile: 4 * 1024 * 1024, replyFile: 16 * 1024 };

const ONCE = new Set(['answer', 'later', 'notApplicable', 'followUpsDone', 'approve', 'requestChanges']);
const twice = (ids) => ids.filter((id, i) => ids.indexOf(id) !== i);

/** The file that holds a workflow version, under <state>/plans/ (ADR-0014). */
export const workflowFileName = ({ name, version }) => `_workflows/${name}-${version}.json`;

/** Problems with a plan state file; workflow is the definition it names, files the names in its folder. */
export function planProblems(plan, workflow, files) {
  const problems = [];
  if (plan.workflow.name !== workflow.name || plan.workflow.version !== workflow.version) problems.push(`the plan follows workflow ${plan.workflow.name} ${plan.workflow.version}, not ${workflow.name} ${workflow.version}`);
  const steps = plan.steps.map((s) => s.id).join(',');
  const expected = workflow.steps.map((s) => s.id).join(',');
  if (steps !== expected) problems.push(`steps must be ${expected}, in that order`);
  for (const step of plan.steps) {
    if (step.status === 'notApplicable' && (!step.notApplicableReason || !step.decidedBy)) problems.push(`${step.id} needs a reason`);
    if (step.status !== 'notApplicable' && step.notApplicableReason !== null) problems.push(`${step.id} has a reason but is not "not applicable"`);
  }
  for (const id of twice(plan.questions.map((q) => q.id))) problems.push(`question ${id} appears twice`);
  const base = new Set(workflow.questions.map((q) => q.id));
  for (const q of plan.questions) {
    if (q.id.startsWith('Q-') && (!base.has(q.id) || q.step !== 'S3')) problems.push(`${q.id} is not a base question of S3`);
    if (q.id.startsWith('F-') && q.step !== 'S4') problems.push(`${q.id}: follow-up questions belong to S4`);
    if (q.status === 'open' && (q.answer !== null || q.answeredAt !== null)) problems.push(`${q.id}: an open question has no answer`);
    if (q.status !== 'open' && (q.answer === null || q.answeredAt === null || q.source === null)) problems.push(`${q.id}: an answered question needs its answer and date`);
  }
  if (plan.steps.find((s) => s.id === 'S3')?.status === 'done') {
    for (const { id } of workflow.questions) {
      const q = plan.questions.find((p) => p.id === id);
      if (!q) problems.push(`S3 is done but base question ${id} is missing`);
      else if (q.status !== 'answered' && q.status !== 'notApplicable') problems.push(`S3 is done but ${id} is still ${q.status}`);
    }
  }
  for (const id of twice(plan.outputs.map((o) => o.id))) problems.push(`output ${id} appears twice`);
  for (const output of plan.outputs) if (!files.includes(output.file)) problems.push(`output file ${output.file} is missing`);
  const waiting = plan.waitingFor;
  if (waiting) {
    const step = plan.steps.find((s) => s.id === waiting.step);
    if (step?.status !== 'waitingForSimon') problems.push(`${waiting.step} must be waitingForSimon`);
    if (waiting.kind === 'approval') {
      const closes = workflow.steps.find((s) => s.id === waiting.step)?.approval;
      if (closes !== waiting.approval) problems.push(`${waiting.approval} does not close ${waiting.step}`);
      for (const id of waiting.outputs) if (!plan.outputs.some((o) => o.id === id)) problems.push(`waiting for unknown output ${id}`);
    }
  }
  return problems;
}

/** Problems with a reply Switchboard is about to write, against the plan as it stands. */
export function replyProblems(reply, plan) {
  if (reply.planId !== plan.id) return ['the reply is for another plan'];
  if (reply.revision !== plan.revision) return ['the plan has moved on: reload it'];
  const waiting = plan.waitingFor;
  if (reply.target.startsWith('Q-') || reply.target.startsWith('F-')) {
    const question = plan.questions.find((q) => q.id === reply.target);
    if (!question) return [`there is no question ${reply.target}`];
    if (question.status === 'answered' || question.status === 'notApplicable') return [`${reply.target} is already answered`];
    if (waiting?.kind !== 'answers' || waiting.step !== question.step) return [`the plan is not waiting for an answer to ${reply.target}`];
    return [];
  }
  if (reply.kind === 'followUpsDone') return waiting?.kind === 'followUpsDone' ? [] : ['the plan is not waiting for the follow-up questions to end'];
  if (waiting?.kind !== 'approval' || waiting.approval !== reply.target) return [`the plan is not waiting for ${reply.target}`];
  if (reply.part) {
    const output = plan.outputs.find((o) => o.id === reply.part.output);
    if (!output) return [`there is no output ${reply.part.output}`];
    if (!output.parts.some((p) => p.id === reply.part.id)) return [`there is no part ${reply.part.id} in ${output.id}`];
  }
  return [];
}

/** The file name of a reply under replies/. A reply that acts is named after its target and revision,
 * and created with exclusive create, so a double click or a second tab cannot act twice. */
export function replyFileName(reply, suffix) {
  if (ONCE.has(reply.kind)) return `${reply.target}-r${reply.revision}.json`;
  if (!/^[0-9a-f]{8}$/.test(suffix ?? '')) throw new Error('a comment needs a random suffix of 8 hex digits');
  return `comment-${reply.at.replace(/\D/g, '')}-${suffix}.json`;
}

/** Problems with a board copy, for the plan it belongs to. */
export function boardProblems(board, plan) {
  if (board.planId !== plan.id) return ['the board copy is for another plan'];
  const problems = [];
  const numbers = board.issues.map((i) => i.number);
  for (const n of twice(numbers)) problems.push(`issue #${n} appears twice`);
  const gates = new Set(board.gates.map((g) => g.id));
  for (const issue of board.issues) {
    for (const n of issue.blockedBy) if (!numbers.includes(n)) problems.push(`#${issue.number} is blocked by unknown issue #${n}`);
    if (issue.parent !== null && !numbers.includes(issue.parent)) problems.push(`#${issue.number} has unknown parent #${issue.parent}`);
    if (issue.gate !== null && !gates.has(issue.gate)) problems.push(`#${issue.number} has unknown gate ${issue.gate}`);
  }
  return problems;
}
