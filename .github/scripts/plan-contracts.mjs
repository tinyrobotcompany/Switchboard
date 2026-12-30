// Rules of the Plan file contracts that a JSON Schema cannot express (SWB-085, docs/contracts/plan-state.md
// and board-copy.md). This is the reference the backend reader and the planner skills follow; each
// function returns a list of problems, empty when the file is sound.
export const LIMITS = { planFile: 1024 * 1024, outputFile: 1024 * 1024, boardFile: 4 * 1024 * 1024, replyFile: 16 * 1024 };

const ONCE = new Set(['answer', 'later', 'notApplicable', 'followUpsDone', 'moreFollowUps', 'approve', 'requestChanges', 'approveBatch']);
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
  // WF-02: steps start in order, so the steps not started yet are the last ones. A change approved
  // in A7 may reopen an earlier step while later ones stay done, so only this much is checked.
  const firstNotStarted = plan.steps.find((s) => s.status === 'notStarted');
  const startedAfter = firstNotStarted && plan.steps.slice(plan.steps.indexOf(firstNotStarted) + 1).find((s) => ['working', 'waitingForSimon', 'done'].includes(s.status));
  if (startedAfter) problems.push(`${startedAfter.id} has started, but the earlier step ${firstNotStarted.id} has not`);
  for (const id of twice(plan.questions.map((q) => q.id))) problems.push(`question ${id} appears twice`);
  const base = new Set(workflow.questions.map((q) => q.id));
  for (const q of plan.questions) {
    if (q.id.startsWith('Q-') && (!base.has(q.id) || q.step !== 'S3')) problems.push(`${q.id} is not a base question of S3`);
    if (q.id.startsWith('F-') && !['S4', 'S8'].includes(q.step)) problems.push(`${q.id}: follow-up questions belong to S4 or S8`);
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
  for (const step of plan.steps) {
    if (step.status !== 'waitingForSimon' || step.id === waiting?.step) continue;
    problems.push(waiting ? `${step.id} is waitingForSimon, but the plan waits for ${waiting.step}` : `${step.id} is waitingForSimon, but the plan waits for nothing`);
  }
  if (waiting) {
    const step = plan.steps.find((s) => s.id === waiting.step);
    if (step?.status !== 'waitingForSimon') problems.push(`${waiting.step} must be waitingForSimon`);
    if (waiting.kind === 'answers') {
      if (!['S3', 'S4', 'S8'].includes(waiting.step)) problems.push('answers are only waited for in S3 or S4, or during S8 setup');
      else if (!plan.questions.some((q) => q.step === waiting.step && (q.status === 'open' || q.status === 'later'))) problems.push(`waiting for answers in ${waiting.step}, but it has no open question`);
    }
    if (waiting.kind === 'followUpsDone' && waiting.step !== 'S4') problems.push('the end of the follow-up questions is only waited for in S4');
    if (waiting.kind === 'approval') {
      if (waiting.approvalRevision > plan.revision) problems.push('approvalRevision exceeds the plan revision');
      const closes = workflow.steps.find((s) => s.id === waiting.step)?.approval;
      if (closes !== waiting.approval) problems.push(`${waiting.approval} does not close ${waiting.step}`);
      for (const id of waiting.outputs) if (!plan.outputs.some((o) => o.id === id)) problems.push(`waiting for unknown output ${id}`);
    }
  }
  problems.push(...historyProblems(plan));
  return problems;
}

const RECORDED = /^([a-z0-9][a-z0-9-]{0,63}) sha256 ([0-9a-f]{64})$/;

/** Recorded outputs in the history (RR2, RR11), and an approval waited on again only on outputs recorded anew since
 * Simon asked for changes (RR3 to RR5). "Since" is the order of the history, never its times (RR4). */
function historyProblems(plan) {
  const problems = [];
  const recordings = []; // Sound recordings, in history order: { index, output, sha256 }.
  plan.history.forEach((entry, index) => {
    if (entry.kind !== 'outputRecorded') return;
    const match = entry.by === 'planner' && entry.source === 'planner' && /^S[0-9]+$/.test(entry.target) && typeof entry.text === 'string' ? RECORDED.exec(entry.text) : null;
    if (!match) { problems.push(`history[${index}]: outputRecorded needs by planner, source planner, a step as target and "<output id> sha256 <64 lowercase hex>" as text`); return; }
    const [, output, sha256] = match;
    if (!plan.outputs.some((o) => o.id === output && o.step === entry.target)) { problems.push(`history[${index}]: outputRecorded names ${output}, which is not an output of ${entry.target}`); return; }
    recordings.push({ index, output, sha256 });
  });
  const waiting = plan.waitingFor;
  if (waiting?.kind !== 'approval') return problems;
  const asks = plan.history.flatMap((h, index) => (h.kind === 'changesRequested' && h.target === waiting.approval ? [index] : []));
  if (asks.length === 0) return problems;
  const asked = asks.at(-1);
  const recordedAnew = (output) => {
    const latest = recordings.findLast((r) => r.output === output); // The output as it now is.
    if (latest === undefined || latest.index < asked) return false;
    // Each version Simon asked to change, in any round (RR14).
    const rejected = asks.map((a) => recordings.findLast((r) => r.output === output && r.index < a)?.sha256);
    return !rejected.includes(latest.sha256);
  };
  // Every output of the step, not only those the wait lists (RR15).
  if (!plan.outputs.filter((o) => o.step === waiting.step).every((o) => recordedAnew(o.id))) problems.push(`${waiting.approval} waits again after Simon asked for changes, but no output of ${waiting.step} was recorded since`);
  return problems;
}

/** Problems with a reply Switchboard is about to write, against the plan as it stands. */
export function replyProblems(reply, plan) {
  if (reply.planId !== plan.id) return ['the reply is for another plan'];
  const waiting = plan.waitingFor;
  if (reply.target === 'A4') return ['Review repository setup on GitHub. Only Simon’s merge completes A4.'];
  if (reply.target === 'A3' && reply.kind === 'approve' && !plan.repository.isNew) return ['Merge the documentation PR to approve A3.'];
  const sameApproval = waiting?.kind === 'approval' && waiting.approval === reply.target
    && ['approve', 'requestChanges', 'comment', 'approveBatch'].includes(reply.kind);
  const opening = sameApproval ? waiting.approvalRevision ?? plan.revision : plan.revision;
  if (!(reply.revision >= opening && reply.revision <= plan.revision)) return ['the plan has moved on: reload it'];
  if (reply.target.startsWith('Q-') || reply.target.startsWith('F-')) {
    const question = plan.questions.find((q) => q.id === reply.target);
    if (!question) return [`there is no question ${reply.target}`];
    if (question.status === 'answered' || question.status === 'notApplicable') return [`${reply.target} is already answered`];
    if (reply.kind === 'later' && question.status === 'later') return [`${reply.target} is already left for later`];
    if (waiting?.kind !== 'answers' || waiting.step !== question.step) return [`the plan is not waiting for an answer to ${reply.target}`];
    return [];
  }
  if (reply.kind === 'followUpsDone' || reply.kind === 'moreFollowUps') return waiting?.kind === 'followUpsDone' && reply.target === waiting.step ? [] : ['the plan is not waiting for the follow-up questions to end'];
  // BA15: a batch is approved only at A6 (agreed with plan mode on #244).
  if (reply.kind === 'approveBatch' && reply.target !== 'A6') return ['approveBatch is only for A6'];
  if (waiting?.kind !== 'approval' || waiting.approval !== reply.target) return [`the plan is not waiting for ${reply.target}`];
  if (reply.kind === 'approveBatch') return batchProblems(reply.issues ?? []);
  if (reply.part) {
    const output = plan.outputs.find((o) => o.id === reply.part.output);
    if (!output) return [`there is no output ${reply.part.output}`];
    if (!waiting.outputs.includes(reply.part.output)) return [`${reply.target} is not for output ${reply.part.output}`];
    if (!output.parts.some((p) => p.id === reply.part.id)) return [`there is no part ${reply.part.id} in ${output.id}`];
  }
  return [];
}

/** BA15: 1 to 20 issues, each once, each a whole number from 1 to 999999999 (FR2). */
function batchProblems(issues) {
  if (issues.length === 0 || issues.length > 20) return ['a batch holds 1 to 20 issues'];
  if (issues.some((issue) => !Number.isInteger(issue) || issue < 1 || issue > 999999999)) return ['an issue number is a whole number from 1 to 999999999'];
  const twice = issues.find((issue, i) => issues.indexOf(issue) !== i);
  return twice === undefined ? [] : [`#${twice} is in the batch twice`];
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
  if (board.repository !== plan.repository.name) return [`the board copy is for ${board.repository}, not ${plan.repository.name}`];
  const problems = [];
  const numbers = board.issues.map((i) => i.number);
  for (const n of twice(numbers)) problems.push(`issue #${n} appears twice`);
  for (const id of twice(board.gates.map((g) => g.id))) problems.push(`gate ${id} appears twice`);
  const gates = new Set(board.gates.map((g) => g.id));
  const epics = new Set(board.issues.filter((i) => i.epic).map((i) => i.number));
  for (const issue of board.issues) {
    for (const n of issue.blockedBy) if (!numbers.includes(n)) problems.push(`#${issue.number} is blocked by unknown issue #${n}`);
    if (issue.blockedBy.includes(issue.number)) problems.push(`#${issue.number} is blocked by itself`);
    if (issue.parent !== null && !numbers.includes(issue.parent)) problems.push(`#${issue.number} has unknown parent #${issue.parent}`);
    else if (issue.parent !== null && !epics.has(issue.parent)) problems.push(`#${issue.number}: its parent #${issue.parent} is not an epic`);
    if (issue.gate !== null && !gates.has(issue.gate)) problems.push(`#${issue.number} has unknown gate ${issue.gate}`);
  }
  return problems;
}

/** The layers of a stack review, in the order TCH-02 names them; the output's parts are these rows (PIX-05). */
export const STACK_LAYERS = [
  { id: 'language-runtime', label: 'Language and runtime' },
  { id: 'backend', label: 'Backend' },
  { id: 'frontend-mobile', label: 'Frontend or mobile' },
  { id: 'data-storage', label: 'Data and storage' },
  { id: 'hosting-iac', label: 'Hosting and infrastructure (IaC)' },
  { id: 'ci-cd', label: 'CI/CD' },
  { id: 'testing', label: 'Testing' },
  { id: 'identity-security', label: 'Identity and security' },
  { id: 'ai-agents', label: 'AI and agent frameworks' },
];

// Controls, format characters (bidi marks, zero-width characters, the BOM) and line or paragraph separators.
const HIDDEN = /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/u;

/** Why a fact's source is not a plain https link to the host it shows, or null. Parsed, never only pattern-matched. */
function sourceProblemOf(source) {
  if (HIDDEN.test(source)) return 'holds a hidden or control character';
  const shown = /^https:\/\/([^/?#:]*)/i.exec(source)?.[1].toLowerCase() ?? '';
  // A host whose last label is a number (decimal, or hex as 0x...) is an IP address to a URL parser (WHATWG, IPv4):
  // never a source (APB5).
  if (/(^|\.)(0x[0-9a-f]*|[0-9]+)$/.test(shown)) return 'must not be an IP address';
  let url;
  try { url = new URL(source); } catch { return 'is not a URL'; }
  if (url.protocol !== 'https:') return 'must be https';
  if (url.username || url.password) return 'must not hold a user name or password';
  if (!/^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(url.hostname) || url.hostname !== shown) return 'must open the host it shows';
  return null;
}

const isRealDate = (text) => {
  const [year, month, day] = text.split('-').map(Number);
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
};

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = (value) => typeof value === 'string';
const listOf = (value, each) => Array.isArray(value) && value.every(each);

/** Why a review or its output does not have the shape the rules read, or null: the rules never crash on input
 * the schema would refuse, and callers run the schema first (docs/contracts/stack-review.md). */
function shapeProblem(review, output) {
  if (!isObject(output) || !listOf(output.parts, (p) => isObject(p) && isText(p.id) && isText(p.label))) return 'the stack review output is not shaped as plan-state.schema.json says';
  const layer = (l) => isObject(l) && isText(l.id) && isText(l.label) && isText(l.proposal) && (l.choice === null || isText(l.choice))
    && (l.adr === null || isText(l.adr)) && listOf(l.basedOn, isText) && Array.isArray(l.alternatives);
  const fact = (f) => isObject(f) && isText(f.layer) && isText(f.source) && isText(f.checkedAt);
  if (!isObject(review) || !isText(review.planId) || !isObject(review.standard) || !isText(review.standard.file)
    || !listOf(review.layers, layer) || !listOf(review.facts, fact)) return 'the stack review does not match stack-review.schema.json: check it with the schema first';
  return null;
}

/** Problems with a stack review (docs/contracts/stack-review.md), for the plan and output that hold it.
 * Run after the schema: it relies on the shapes the schema checks. */
export function stackReviewProblems(review, plan, output) {
  if (!output) return ['the stack review has no output in the plan'];
  const shape = shapeProblem(review, output);
  if (shape) return [shape];
  const problems = [];
  if (output.kind !== 'stackReview') problems.push('the stack review output must be of kind stackReview');
  if (output.step !== 'S5') problems.push('the stack review output belongs to S5');
  if (output.file !== 'stack-review.json') problems.push('the stack review output file must be stack-review.json');
  if (HIDDEN.test(review.standard.file)) problems.push('/standard/file: holds a hidden or control character');
  if (review.planId !== plan.id) problems.push(`the stack review is for ${review.planId}, not ${plan.id}`);
  const order = STACK_LAYERS.map((l) => l.id).join(', ');
  if (review.layers.map((l) => l.id).join(', ') !== order) problems.push(`layers must be ${order}, once each, in that order`);
  // Fixed values are compared with the contract, never only with each other (both come from the planner).
  const parts = output.parts.map((p) => `${p.id}=${p.label}`).join(', ');
  if (parts !== STACK_LAYERS.map((l) => `${l.id}=${l.label}`).join(', ')) problems.push('the output parts must be the nine layers with their labels, in order');
  for (const layer of review.layers) {
    const fixed = STACK_LAYERS.find((l) => l.id === layer.id);
    if (fixed && layer.label !== fixed.label) problems.push(`${layer.id}: its label must be "${fixed.label}"`);
  }
  const applicable = new Set();
  for (const layer of review.layers) {
    const inUse = layer.proposal !== 'notApplicable';
    if (inUse) applicable.add(layer.id);
    if (inUse && layer.alternatives.length === 0) problems.push(`${layer.id}: keep and change need an alternative`);
    // Keep is the standard as it stands; any departure, a narrower choice included, is a change (TCH-05).
    if (layer.proposal === 'keep' && layer.choice !== null) problems.push(`${layer.id}: keep is the standard as it stands, so it names no choice`);
    if (layer.proposal === 'change' && layer.choice === null) problems.push(`${layer.id}: a change names its choice`);
    if (!inUse && layer.choice !== null) problems.push(`${layer.id}: a layer that is not applicable has no choice`);
    if (layer.proposal === 'change' && layer.adr === null) problems.push(`${layer.id}: a change names its ADR`);
    if (layer.proposal !== 'change' && layer.adr !== null) problems.push(`${layer.id}: only a change names an ADR`);
    for (const id of layer.basedOn) {
      const question = plan.questions.find((q) => q.id === id);
      if (!question) problems.push(`${layer.id}: question ${id} is not in the plan`);
      else if (question.status !== 'answered' && question.status !== 'notApplicable') problems.push(`${layer.id}: question ${id} is not answered`);
    }
  }
  review.facts.forEach((fact, index) => {
    if (!isRealDate(fact.checkedAt)) problems.push(`/facts/${index}/checkedAt: must be a real date`);
    const sourceProblem = sourceProblemOf(fact.source);
    if (sourceProblem) problems.push(`/facts/${index}/source: ${sourceProblem}`);
    if (!applicable.has(fact.layer) && review.layers.some((l) => l.id === fact.layer)) problems.push(`a fact names ${fact.layer}, which is not applicable`);
  });
  for (const id of applicable) if (!review.facts.some((f) => f.layer === id)) problems.push(`${id}: needs a fact checked (TCH-04)`);
  return problems;
}
