// The Plan file contracts (SWB-085, ADR-0010, ADR-0011, ADR-0013): every fixture in test/fixtures/plan
// is checked against its schema and the rules a schema cannot express. Readers in Switchboard and the
// planner skills are tested against the same files.
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { validate } from './json-schema-lite.mjs';
import { LIMITS, planProblems, replyFileName, replyProblems, boardProblems, stackReviewProblems, workflowFileName } from './plan-contracts.mjs';

const repo = fileURLToPath(new URL('../../', import.meta.url));
const read = (file) => JSON.parse(readFileSync(path.join(repo, file), 'utf8'));
const schema = { plan: read('docs/contracts/plan-state.schema.json'), reply: read('docs/contracts/plan-reply.schema.json'), board: read('docs/contracts/board-copy.schema.json'), stackReview: read('docs/contracts/stack-review.schema.json') };
const fixtures = path.join(repo, 'test/fixtures/plan');
const workflow = read('test/fixtures/plan/workflows/standard-1.json');
const goodPlans = readdirSync(path.join(fixtures, 'good'));
const planFolder = (name) => path.join(fixtures, 'good', name);
const loadPlan = (name) => JSON.parse(readFileSync(path.join(planFolder(name), 'plan.json'), 'utf8'));
const clone = (value) => structuredClone(value);

test('the fixture copy of the workflow is the one in docs/plan/PRD.md, word for word, kept once per version', () => {
  assert.equal(workflowFileName(workflow), '_workflows/standard-1.json');
  assert.equal(path.basename(workflowFileName(workflow)), 'standard-1.json');
  const prd = readFileSync(path.join(repo, 'docs/plan/PRD.md'), 'utf8');
  const rows = (from, to) => prd.slice(prd.indexOf(from), prd.indexOf(to)).split('\n').filter((l) => /^\| (S\d+|Q-\d+) \|/.test(l)).map((l) => l.slice(2, -2).split(' | '));
  const clean = (s) => s.replace(/\*\*/g, '').trim();
  assert.deepEqual(workflow.steps.map((s) => [s.id, s.name, s.does, s.output, s.exit]),
    rows('### 5.1 Steps', 'Steps S1 to S10 run').map(([id, name, does, output, exit]) => [id, name, clean(does), clean(output), clean(exit)]));
  assert.deepEqual(workflow.questions.map((q) => [q.id, q.group, q.text]),
    rows('### 5.2 Base questions', 'Changing the base questions').map(([id, group, text]) => [id, group, clean(text)]));
});

test('there are good fixtures for a plan answering questions, one waiting for A1 with its stack review, one waiting for A2, and one building', () => {
  assert.deepEqual(goodPlans.sort(), ['plant-care-a1', 'plant-care-a2', 'plant-care-s3', 'switchboard-build']);
});

for (const name of goodPlans) {
  test(`good plan ${name}: matches the schema and the plan rules, within the size limits`, () => {
    const folder = planFolder(name);
    const plan = loadPlan(name);
    assert.deepEqual(validate(schema.plan, plan), []);
    assert.deepEqual(planProblems(plan, workflow, readdirSync(folder)), []);
    assert.ok(statSync(path.join(folder, 'plan.json')).size <= LIMITS.planFile);
    for (const output of plan.outputs) assert.ok(statSync(path.join(folder, output.file)).size <= LIMITS.outputFile);
    for (const output of plan.outputs.filter((o) => o.kind === 'stackReview')) {
      const review = JSON.parse(readFileSync(path.join(folder, output.file), 'utf8'));
      assert.deepEqual([...validate(schema.stackReview, review), ...stackReviewProblems(review, plan, output)], [], output.file);
    }
    if (existsSync(path.join(folder, 'board.json'))) {
      const board = JSON.parse(readFileSync(path.join(folder, 'board.json'), 'utf8'));
      assert.deepEqual(validate(schema.board, board), []);
      assert.deepEqual(boardProblems(board, plan), []);
      assert.ok(statSync(path.join(folder, 'board.json')).size <= LIMITS.boardFile);
    }
    const replies = path.join(folder, 'replies');
    for (const file of existsSync(replies) ? readdirSync(replies).filter((f) => f.endsWith('.json')) : []) {
      const reply = JSON.parse(readFileSync(path.join(replies, file), 'utf8'));
      assert.deepEqual(validate(schema.reply, reply), [], file);
      assert.deepEqual(replyProblems(reply, plan), [], file);
      assert.equal(file, replyFileName(reply, reply.kind === 'comment' ? file.slice(-13, -5) : undefined), file);
      assert.ok(statSync(path.join(replies, file)).size <= LIMITS.replyFile);
    }
  });
}

test('the hostile plan is valid, so every reader must show its HTML, links and control characters as text', () => {
  const folder = path.join(fixtures, 'hostile');
  const plan = JSON.parse(readFileSync(path.join(folder, 'plan.json'), 'utf8'));
  assert.deepEqual(validate(schema.plan, plan), []);
  assert.deepEqual(planProblems(plan, workflow, readdirSync(folder)), []);
  assert.ok(plan.idea.includes('<script>'), 'the hostile idea holds a script tag');
  assert.match(readFileSync(path.join(folder, 'prd.md'), 'utf8'), /javascript:/);
});

const badFiles = {
  'plan-extra-field.json': [schema.plan, '/githubToken: is not allowed'],
  'plan-output-outside-folder.json': [schema.plan, '/outputs/0/file: must match'],
  'plan-approval-without-outputs.json': [schema.plan, 'must match exactly one'],
  'reply-changes-without-comment.json': [schema.reply, 'must match exactly one'],
  'board-script-link.json': [schema.board, '/issues/0/url: must match'],
};

test('every bad fixture is refused by its schema, for the expected reason', () => {
  assert.deepEqual(readdirSync(path.join(fixtures, 'bad')).sort(), Object.keys(badFiles).sort());
  for (const [file, [shape, reason]] of Object.entries(badFiles)) {
    const errors = validate(shape, JSON.parse(readFileSync(path.join(fixtures, 'bad', file), 'utf8')));
    assert.ok(errors.some((e) => e.includes(reason)), `${file}: ${JSON.stringify(errors)}`);
  }
});

test('the schema refuses an over-long idea, an unknown planner and a path as a plan id', () => {
  const plan = loadPlan('plant-care-s3');
  assert.ok(validate(schema.plan, { ...plan, idea: 'x'.repeat(4001) }).some((e) => e.includes('/idea: is longer than 4000')));
  assert.ok(validate(schema.plan, { ...plan, planner: { agent: 'gemini', terminal: null } }).some((e) => e.includes('/planner/agent')));
  assert.ok(validate(schema.plan, { ...plan, id: '../etc' }).some((e) => e.includes('/id: must match')));
  assert.ok(validate(schema.plan, { ...plan, workflow: { ...plan.workflow, steps: [] } }).some((e) => e.includes('/workflow/steps: is not allowed')));
});

test('plan rules: steps follow the recorded workflow, and what the plan waits for exists', () => {
  const plan = loadPlan('plant-care-a2');
  const files = readdirSync(planFolder('plant-care-a2'));
  const broken = (change) => { const p = clone(plan); change(p); return planProblems(p, workflow, files); };
  assert.ok(broken((p) => p.steps.reverse()).some((e) => e.includes('steps must be')));
  assert.ok(broken((p) => { p.workflow.version = 2; }).some((e) => e.includes('follows workflow standard 2, not standard 1')));
  assert.ok(broken((p) => { p.waitingFor.approval = 'A3'; }).some((e) => e.includes('A3 does not close S6')));
  assert.ok(broken((p) => { p.waitingFor.outputs = ['missing']; }).some((e) => e.includes('unknown output missing')));
  assert.ok(broken((p) => { p.outputs[0].file = 'gone.md'; }).some((e) => e.includes('gone.md is missing')));
  assert.ok(broken((p) => { p.steps[5].status = 'working'; }).some((e) => e.includes('S6 must be waitingForSimon')));
  assert.ok(broken((p) => { p.steps[1].status = 'notApplicable'; p.steps[1].notApplicableReason = null; }).some((e) => e.includes('S2 needs a reason')));
  assert.ok(broken((p) => { p.questions[0].status = 'open'; }).some((e) => e.includes('Q-01: an open question has no answer')));
  assert.ok(broken((p) => { p.questions[0].answer = null; }).some((e) => e.includes('Q-01: an answered question needs its answer and date')));
  assert.ok(broken((p) => { p.questions.push({ ...p.questions[0], id: 'Q-99' }); }).some((e) => e.includes('Q-99 is not a base question')));
  assert.ok(broken((p) => { p.questions.push({ ...p.questions[0], id: 'F-01', step: 'S3' }); }).some((e) => e.includes('F-01: follow-up questions belong to S4')));
  assert.ok(broken((p) => { p.questions.push(clone(p.questions[0])); }).some((e) => e.includes('Q-01 appears twice')));
});

test('plan rules: S3 is done only when every base question is answered or not applicable', () => {
  const plan = loadPlan('plant-care-a2');
  const files = readdirSync(planFolder('plant-care-a2'));
  const broken = (change) => { const p = clone(plan); change(p); return planProblems(p, workflow, files); };
  assert.ok(broken((p) => { p.questions = p.questions.filter((q) => q.id !== 'Q-21'); }).some((e) => e.includes('S3 is done but base question Q-21 is missing')));
  assert.ok(broken((p) => { Object.assign(p.questions[0], { status: 'later' }); }).some((e) => e.includes('S3 is done but Q-01 is still later')));
  const s3 = loadPlan('plant-care-s3');
  assert.deepEqual(planProblems(s3, workflow, readdirSync(planFolder('plant-care-s3'))), [], 'while S3 waits for answers, base questions may still be open or missing');
});

test('replies: acted on once, only for what the plan still waits for', () => {
  const s3 = loadPlan('plant-care-s3');
  const a2 = loadPlan('plant-care-a2');
  const reply = (plan, fields) => ({ schemaVersion: 1, planId: plan.id, revision: plan.revision, at: '2026-12-14T10:00:00Z', source: 'tab', text: null, part: null, ...fields });
  const open = s3.questions.find((q) => q.status === 'open').id;
  const answered = s3.questions.find((q) => q.status === 'answered').id;
  assert.deepEqual(replyProblems(reply(s3, { kind: 'answer', target: open, text: 'iPhone only' }), s3), []);
  assert.ok(replyProblems(reply(s3, { kind: 'answer', target: answered, text: 'x' }), s3).some((e) => e.includes('already answered')));
  assert.ok(replyProblems(reply(s3, { kind: 'answer', target: open, text: 'x', revision: s3.revision - 1 }), s3).some((e) => e.includes('the plan has moved on')));
  assert.ok(replyProblems(reply(s3, { kind: 'answer', target: open, text: 'x', planId: 'other' }), s3).some((e) => e.includes('another plan')));
  assert.ok(replyProblems(reply(s3, { kind: 'answer', target: 'Q-99', text: 'x' }), s3).some((e) => e.includes('no question Q-99')));
  assert.ok(replyProblems(reply(s3, { kind: 'approve', target: 'A2' }), s3).some((e) => e.includes('not waiting for A2')));
  assert.ok(replyProblems(reply(s3, { kind: 'followUpsDone', target: 'S4' }), s3).some((e) => e.includes('not waiting for the follow-up questions to end')));
  assert.deepEqual(replyProblems(reply(a2, { kind: 'approve', target: 'A2' }), a2), []);
  assert.deepEqual(replyProblems(reply(a2, { kind: 'comment', target: 'A2', text: 'More', part: { output: 'prd', id: 'PLT-01' } }), a2), []);
  assert.ok(replyProblems(reply(a2, { kind: 'comment', target: 'A2', text: 'x', part: { output: 'prd', id: 'NOPE' } }), a2).some((e) => e.includes('no part NOPE in prd')));
  assert.ok(replyProblems(reply(a2, { kind: 'comment', target: 'A2', text: 'x', part: { output: 'adr', id: 'x' } }), a2).some((e) => e.includes('no output adr')));
  const waitingFollowUps = { ...clone(s3), waitingFor: { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] } };
  assert.deepEqual(replyProblems(reply(waitingFollowUps, { kind: 'followUpsDone', target: 'S4' }), waitingFollowUps), []);
});

test('replies: an open question is answered only while the plan waits for answers in its step', () => {
  const s3 = loadPlan('plant-care-s3');
  const open = s3.questions.find((q) => q.status === 'open').id;
  const answer = (plan) => replyProblems({ schemaVersion: 1, planId: plan.id, revision: plan.revision, at: '2026-12-14T10:00:00Z', source: 'tab', kind: 'answer', target: open, text: 'iPhone only', part: null }, plan);
  const waiting = (waitingFor) => ({ ...clone(s3), waitingFor });
  const notWaiting = `the plan is not waiting for an answer to ${open}`;
  assert.ok(answer(waiting({ kind: 'approval', step: 'S6', approval: 'A2', outputs: ['prd'] })).some((e) => e.includes(notWaiting)));
  assert.ok(answer(waiting({ kind: 'answers', step: 'S4', approval: null, outputs: [] })).some((e) => e.includes(notWaiting)));
  assert.ok(answer(waiting({ kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] })).some((e) => e.includes(notWaiting)));
  assert.ok(answer(waiting(null)).some((e) => e.includes(notWaiting)));
  const kindFor = (kind, target) => validate(schema.reply, { schemaVersion: 1, planId: s3.id, revision: s3.revision, at: '2026-12-14T10:00:00Z', source: 'tab', kind, target, text: kind === 'answer' ? 'x' : null, part: null });
  assert.notDeepEqual(kindFor('approve', open), [], 'an approval cannot target a question');
  assert.notDeepEqual(kindFor('answer', 'A2'), [], 'an answer cannot target an approval');
});

test('plan rules: no step has started while an earlier one has not (WF-02), though an approved change may reopen a step', () => {
  const plan = loadPlan('plant-care-a2');
  const files = readdirSync(planFolder('plant-care-a2'));
  const broken = (change) => { const p = clone(plan); change(p); return planProblems(p, workflow, files); };
  const step = (p, id) => p.steps.find((st) => st.id === id);
  assert.ok(broken((p) => { step(p, 'S8').status = 'working'; }).some((e) => e.includes('S8 has started, but the earlier step S7 has not')));
  assert.deepEqual(broken((p) => { for (const id of ['S7', 'S8', 'S9', 'S10']) step(p, id).status = 'done'; }), [], 'A7 may send a change back to S6 while later steps stay done');
  assert.ok(!broken((p) => { Object.assign(step(p, 'S12'), { status: 'notApplicable', notApplicableReason: 'No feedback round', decidedBy: 'simon' }); }).some((e) => e.includes('has started')), 'a later step may be marked not applicable ahead of time');
});

test('plan rules: what the plan waits for belongs to the right step', () => {
  const s3 = loadPlan('plant-care-s3');
  const files = readdirSync(planFolder('plant-care-s3'));
  const waitingIn = (step, waitingFor, change = () => {}) => {
    const p = clone(s3);
    for (const st of p.steps) if (st.status === 'waitingForSimon') st.status = 'working';
    p.steps.find((st) => st.id === step).status = 'waitingForSimon';
    p.waitingFor = waitingFor;
    change(p);
    return planProblems(p, workflow, files);
  };
  assert.ok(waitingIn('S6', { kind: 'answers', step: 'S6', approval: null, outputs: [] }).some((e) => e.includes('answers are only waited for in S3 or S4')));
  assert.ok(waitingIn('S6', { kind: 'followUpsDone', step: 'S6', approval: null, outputs: [] }).some((e) => e.includes('the end of the follow-up questions is only waited for in S4')));
  assert.ok(waitingIn('S4', { kind: 'answers', step: 'S4', approval: null, outputs: [] }).some((e) => e.includes('waiting for answers in S4, but it has no open question')));
  assert.ok(waitingIn('S3', s3.waitingFor, (p) => { p.steps.find((st) => st.id === 'S5').status = 'waitingForSimon'; }).some((e) => e.includes('S5 is waitingForSimon, but the plan waits for S3')));
  assert.ok(waitingIn('S3', null, () => {}).some((e) => e.includes('S3 is waitingForSimon, but the plan waits for nothing')));
});

test('replies: each kind acts only on the step, question or output the plan waits for', () => {
  const s3 = loadPlan('plant-care-s3');
  const a2 = loadPlan('plant-care-a2');
  const reply = (plan, fields) => ({ schemaVersion: 1, planId: plan.id, revision: plan.revision, at: '2026-12-14T10:00:00Z', source: 'tab', text: null, part: null, ...fields });
  const open = s3.questions.find((q) => q.status === 'open').id;
  const leftForLater = { ...clone(s3) };
  leftForLater.questions.find((q) => q.id === open).status = 'later';
  Object.assign(leftForLater.questions.find((q) => q.id === open), { answer: '', answeredAt: '2026-12-14T09:59:00Z', source: 'tab' });
  assert.ok(replyProblems(reply(leftForLater, { kind: 'later', target: open }), leftForLater).some((e) => e.includes(`${open} is already left for later`)));
  assert.deepEqual(replyProblems(reply(leftForLater, { kind: 'answer', target: open, text: 'iPhone only' }), leftForLater), []);
  const waitingFollowUps = { ...clone(s3), waitingFor: { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] } };
  assert.ok(replyProblems(reply(waitingFollowUps, { kind: 'followUpsDone', target: 'S3' }), waitingFollowUps).some((e) => e.includes('the plan is not waiting for the follow-up questions to end')));
  const twoOutputs = clone(a2);
  twoOutputs.outputs.push({ ...clone(twoOutputs.outputs[0]), id: 'other', file: 'prd.md' });
  assert.ok(replyProblems(reply(twoOutputs, { kind: 'comment', target: 'A2', text: 'x', part: { output: 'other', id: twoOutputs.outputs[0].parts[0].id } }), twoOutputs).some((e) => e.includes('A2 is not for output other')));
});

test('a reply that acts has one fixed file name per target and revision, so a second one cannot be created', () => {
  const base = { schemaVersion: 1, planId: 'p', revision: 12, at: '2026-12-14T10:42:05.120Z', source: 'tab', text: null, part: null };
  assert.equal(replyFileName({ ...base, kind: 'approve', target: 'A2' }), 'A2-r12.json');
  assert.equal(replyFileName({ ...base, kind: 'later', target: 'Q-07' }), 'Q-07-r12.json');
  assert.equal(replyFileName({ ...base, kind: 'answer', target: 'Q-07', text: 'x' }), 'Q-07-r12.json');
  assert.equal(replyFileName({ ...base, kind: 'comment', target: 'A2', text: 'x' }, '0a1b2c3d'), 'comment-20261214104205120-0a1b2c3d.json');
  assert.throws(() => replyFileName({ ...base, kind: 'comment', target: 'A2', text: 'x' }), /comment needs a random suffix/);
  assert.throws(() => replyFileName({ ...base, kind: 'comment', target: 'A2', text: 'x' }, '../x'), /comment needs a random suffix/);
});

test('board rules: it belongs to its plan, and issues it links to exist', () => {
  const plan = loadPlan('switchboard-build');
  const board = JSON.parse(readFileSync(path.join(planFolder('switchboard-build'), 'board.json'), 'utf8'));
  const broken = (change) => { const b = clone(board); change(b); return boardProblems(b, plan); };
  assert.ok(broken((b) => { b.planId = 'other'; }).some((e) => e.includes('another plan')));
  assert.ok(broken((b) => { b.issues[1].blockedBy = [9999]; }).some((e) => e.includes('blocked by unknown issue #9999')));
  assert.ok(broken((b) => { b.issues[1].parent = 9999; }).some((e) => e.includes('unknown parent #9999')));
  assert.ok(broken((b) => { b.issues[1].gate = 'PL9'; }).some((e) => e.includes('unknown gate PL9')));
  assert.ok(broken((b) => { b.issues.push(clone(b.issues[0])); }).some((e) => e.includes('appears twice')));
  assert.ok(broken((b) => { b.repository = 'example/other'; }).some((e) => e.includes('the board copy is for example/other, not example/switchboard')));
  assert.ok(broken((b) => { b.issues[2].parent = b.issues[1].number; }).some((e) => e.includes(`#${board.issues[2].number}: its parent #${board.issues[1].number} is not an epic`)));
  assert.ok(broken((b) => { b.issues[1].blockedBy = [b.issues[1].number]; }).some((e) => e.includes(`#${board.issues[1].number} is blocked by itself`)));
  assert.ok(broken((b) => { b.gates.push(clone(b.gates[0])); }).some((e) => e.includes(`gate ${board.gates[0].id} appears twice`)));
});

test('replies: "more follow-ups" answers the wait for the end of the follow-up questions, with the question Simon wants asked', () => {
  const s3 = loadPlan('plant-care-s3');
  const waiting = { ...clone(s3), waitingFor: { kind: 'followUpsDone', step: 'S4', approval: null, outputs: [] } };
  const reply = (plan, fields) => ({ schemaVersion: 1, planId: plan.id, revision: plan.revision, at: '2026-12-15T10:00:00Z', source: 'tab', part: null, kind: 'moreFollowUps', target: 'S4', text: 'What about offline reminders?', ...fields });
  assert.deepEqual(validate(schema.reply, reply(waiting, {})), []);
  assert.ok(validate(schema.reply, reply(waiting, { text: null })).length > 0, 'the question is required');
  assert.deepEqual(replyProblems(reply(waiting, {}), waiting), []);
  assert.ok(replyProblems(reply(s3, {}), s3).some((e) => e.includes('the plan is not waiting for the follow-up questions to end')));
  assert.ok(replyProblems(reply(waiting, { target: 'S3' }), waiting).some((e) => e.includes('the plan is not waiting for the follow-up questions to end')));
  assert.equal(replyFileName(reply(waiting, { revision: 12 })), 'S4-r12.json', 'the same name as "follow-ups done", so only one of the two can be given');
  const recorded = clone(s3);
  recorded.history.push({ at: '2026-12-15T10:00:00Z', kind: 'moreFollowUps', target: 'S4', text: 'What about offline reminders?', by: 'simon', source: 'tab' });
  assert.deepEqual(validate(schema.plan, recorded), []);
});

test('AR1 only approval waits accept a nonnegative integer approvalRevision', () => {
  for (const [fixture, value, valid] of [
    ['plant-care-a1', 0, true], ['plant-care-a1', -1, false], ['plant-care-a1', 1.5, false],
    ['plant-care-a1', '29', false], ['plant-care-a1', null, false], ['plant-care-s3', 1, false],
  ]) {
    const plan = loadPlan(fixture);
    plan.waitingFor.approvalRevision = value;
    assert.equal(validate(schema.plan, plan).length === 0, valid, fixture + ' ' + value);
  }
});

// AR2 covers the same wait across comment revisions.
// #171: the reply rules as a shared table, read here and by the backend's Domain tests, so the two never drift.
test('every shared reply case gets the problem it names, or none', () => {
  const { cases } = JSON.parse(readFileSync(path.join(fixtures, 'reply-cases.json'), 'utf8'));
  assert.ok(cases.length > 0);
  for (const c of cases) {
    const plan = structuredClone(loadPlan(c.plan));
    if (c.patch?.waitingFor) plan.waitingFor = c.patch.waitingFor;
    for (const [id, status] of Object.entries(c.patch?.questions ?? {})) plan.questions.find((q) => q.id === id).status = status;
    const reply = { schemaVersion: 1, planId: plan.id, revision: plan.revision, at: '2026-12-16T12:00:00Z', source: 'tab', part: null, ...c.reply };
    assert.equal(replyProblems(reply, plan)[0] ?? null, c.problem, c.name);
  }
});

// RR1 to RR7: recorded outputs in the history, as a shared table read here and by the backend's Domain tests.
test('every shared history case matches the schema and gets exactly the plan problems it names (RR1 to RR7)', () => {
  const { cases } = JSON.parse(readFileSync(path.join(fixtures, 'history-cases.json'), 'utf8'));
  assert.ok(cases.length >= 20);
  for (const c of cases) {
    const plan = clone(loadPlan('plant-care-a1'));
    const files = [...readdirSync(planFolder('plant-care-a1')), ...(c.patch?.files ?? [])];
    plan.outputs.push(...(c.patch?.outputs ?? []));
    if (c.patch && 'waitingFor' in c.patch) plan.waitingFor = c.patch.waitingFor;
    for (const [id, status] of Object.entries(c.patch?.steps ?? {})) plan.steps.find((s) => s.id === id).status = status;
    plan.history.push(...c.history);
    assert.deepEqual(validate(schema.plan, plan), [], `${c.name}: an outputRecorded entry is a history kind (RR1)`);
    assert.deepEqual(planProblems(plan, workflow, files), c.problems, c.name);
  }
});

test('RR1: outputRecorded is the only history kind added', () => {
  assert.deepEqual(schema.plan.properties.history.items.properties.kind.enum,
    ['answered', 'later', 'notApplicable', 'followUpsDone', 'moreFollowUps', 'approved', 'changesRequested', 'commented', 'stepDone', 'refused', 'outputRecorded']);
});

test('RR9: the plan-state contract describes recorded outputs and the rule on waiting again', () => {
  const contract = readFileSync(path.join(repo, 'docs/contracts/plan-state.md'), 'utf8');
  assert.match(contract, /`outputRecorded`/);
  assert.match(contract, /<output id> sha256 <64 lowercase hex>/);
  assert.match(contract, /waits again after Simon asked for changes, but no output of/);
  assert.match(contract, /which is not an output of/, 'RR11');
  assert.match(contract, /in the same write/, 'RR12: a request for changes ends the wait in the same write');
  assert.match(contract, /in any earlier round/, 'RR14: a version rejected in any round stays refused');
  assert.match(contract, /every output of the step/, 'RR15: every output of the step, not only those the wait lists');
  assert.match(contract, /trust the planner's writer/, 'RR16: the rules read the history, not the files');
});

test('RR10: a minor changeset says the history records each recorded output', () => {
  const note = readFileSync(path.join(repo, '.changeset/plan-review-recorded.md'), 'utf8');
  assert.match(note, /^---\n"switchboard": minor\n---\n/);
  assert.match(note, /records each output the planner records/);
});

// BA15, BA16: A6's batch approval, agreed with plan mode on #244. The schema takes `approveBatch` only with its issues,
// no note and no part, and the reply is named once per approval, as every decision is.
test('approveBatch is a reply of its own: issues in order, no note, no part, one file per A6 wait (BA15, BA16)', () => {
  const plan = { ...clone(loadPlan('switchboard-build')), waitingFor: { kind: 'approval', step: 'S11', approval: 'A6', outputs: [], approvalRevision: 39 } };
  const good = { schemaVersion: 1, planId: plan.id, revision: 39, at: '2026-12-28T09:00:00Z', source: 'tab', kind: 'approveBatch', target: 'A6', text: null, part: null, issues: [12, 14, 9] };
  assert.deepEqual(validate(schema.reply, good), []);
  assert.deepEqual(replyProblems(good, plan), []);
  assert.equal(replyFileName(good), 'A6-r39.json');
  for (const [what, bad] of [
    ['a note', { ...good, text: 'Go' }],
    ['a part', { ...good, part: { output: 'backlog', id: 'x' } }],
    ['no issues field', (({ issues, ...rest }) => rest)(good)],
    ['an issue as a string', { ...good, issues: ['12'] }],
    ['an issue that is not whole', { ...good, issues: [12.5] }],
    ['issues on a plain approve', { ...good, kind: 'approve' }],
    ['the same issue twice (Codex review on #262)', { ...good, issues: [12, 14, 12] }],
  ]) assert.notDeepEqual(validate(schema.reply, bad), [], `the schema refuses ${what}`);
});

test('RSU6 S8 can ask a setup question without reopening intake or approving A4', () => {
  const reply = (plan, fields) => ({planId:plan.id, revision:plan.revision, source:'tab', part:null, ...fields});
  const p = loadPlan('plant-care-a2');
  for (const step of p.steps.slice(5, 7)) step.status = 'done';
  p.steps[7].status = 'waitingForSimon';
  p.waitingFor = {kind:'answers',step:'S8',approval:null,outputs:[]};
  p.questions.push({ ...p.questions.at(-1), id:'F-02', step:'S8', status:'open', answer:null, answeredAt:null, source:null });
  const errors = () => [...validate(schema.plan,p), ...planProblems(p,workflow,readdirSync(planFolder('plant-care-a2')))];
  assert.deepEqual(errors(), []);
  assert.deepEqual(replyProblems(reply(p,{kind:'answer',target:'F-02',text:'Public org/plant'}),p), []);
  assert.ok(replyProblems(reply(p,{kind:'approve',target:'A4'}),p).length);
  p.questions.pop();
  assert.ok(errors().some(e=>e.includes('no open question')));
});
