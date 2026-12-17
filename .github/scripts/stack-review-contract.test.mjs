// The stack review contract (Plan PRD TCH-01 to TCH-07, PIX-05): the file a planner writes in S5 for
// approval A1, checked by docs/contracts/stack-review.schema.json and stackReviewProblems. Rules and
// boundary checklist: docs/contracts/stack-review.md.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { validate } from './json-schema-lite.mjs';
import { stackReviewProblems, STACK_LAYERS } from './plan-contracts.mjs';

const repo = fileURLToPath(new URL('../../', import.meta.url));
const read = (file) => JSON.parse(readFileSync(path.join(repo, file), 'utf8'));
const schema = read('docs/contracts/stack-review.schema.json');
const plan = read('test/fixtures/plan/good/plant-care-a1/plan.json');
const good = read('test/fixtures/plan/good/plant-care-a1/stack-review.json');
const output = plan.outputs.find((o) => o.kind === 'stackReview');
// The order every caller follows: the schema first, the rules only on what it accepted (docs/contracts/stack-review.md).
const problemsOf = (review, forPlan = plan, forOutput = output) => {
  const shape = validate(schema, review);
  return shape.length ? shape : stackReviewProblems(review, forPlan, forOutput);
};

test('the nine layers are the ones TCH-02 names, in its order', () => {
  assert.deepEqual(STACK_LAYERS.map((l) => l.id), ['language-runtime', 'backend', 'frontend-mobile', 'data-storage', 'hosting-iac', 'ci-cd', 'testing', 'identity-security', 'ai-agents']);
});

test('the good review and the hostile review are sound, so every reader must show their text as text', () => {
  assert.deepEqual(problemsOf(good), []);
  const hostile = read('test/fixtures/plan/stack-review/hostile.json');
  assert.deepEqual(problemsOf(hostile), []);
  assert.ok(hostile.layers[0].reason.includes('<script>'));
});

const change = (edit) => { const review = structuredClone(good); edit(review); return review; };
const layer = (review, id) => review.layers.find((l) => l.id === id);
const badReviews = [
  ['a layer is missing', (r) => r.layers.pop(), 'fewer than 9'],
  ['a layer is extra', (r) => r.layers.push(structuredClone(r.layers[0])), 'more than 9'],
  ['a layer appears twice', (r) => { r.layers[1] = structuredClone(r.layers[0]); }, 'layers must be language-runtime, backend'],
  ['layers are out of order', (r) => r.layers.reverse(), 'layers must be language-runtime, backend'],
  ['an unknown layer', (r) => { r.layers[0].id = 'mainframe'; }, '/layers/0/id: must be one of'],
  ['an unknown proposal', (r) => { r.layers[0].proposal = 'maybe'; }, '/layers/0/proposal: must be one of'],
  ['an extra field', (r) => { r.token = 'x'; }, '/token: is not allowed'],
  ['keep without an alternative', (r) => { r.layers[0].alternatives = []; }, 'language-runtime: keep and change need an alternative'],
  ['change without an alternative', (r) => { layer(r, 'frontend-mobile').alternatives = []; }, 'frontend-mobile: keep and change need an alternative'],
  ['change without an ADR', (r) => { layer(r, 'frontend-mobile').adr = null; }, 'frontend-mobile: a change names its ADR'],
  ['keep with an ADR', (r) => { r.layers[0].adr = 'Use Swift'; }, 'language-runtime: only a change names an ADR'],
  ['not applicable with a choice', (r) => { layer(r, 'ai-agents').choice = 'OpenAI'; }, 'ai-agents: a layer that is not applicable has no choice'],
  ['change without a choice', (r) => { layer(r, 'frontend-mobile').choice = null; }, 'frontend-mobile: a change names its choice'],
  ['keep with a choice of its own', (r) => { r.layers[0].choice = 'Swift only'; }, 'language-runtime: keep is the standard as it stands, so it names no choice'],
  ['a keep layer without a fact', (r) => { r.facts = r.facts.filter((f) => f.layer !== 'testing'); }, 'testing: needs a fact checked'],
  ['a fact on a layer that is not applicable', (r) => { r.facts.push({ ...r.facts[0], layer: 'ai-agents' }); }, 'a fact names ai-agents, which is not applicable'],
  ['a fact on an unknown layer', (r) => { r.facts[0].layer = 'mainframe'; }, '/facts/0/layer: must be one of'],
  ['a standard change on an unknown layer', (r) => { r.standardChanges.push({ layer: 'mainframe', proposal: 'x' }); }, '/standardChanges/0/layer: must be one of'],
  ['a reason based on no question', (r) => { r.layers[0].basedOn = []; }, '/layers/0/basedOn: has fewer than 1'],
  ['a reason based on an unknown question', (r) => { r.layers[0].basedOn = ['F-09']; }, 'language-runtime: question F-09 is not in the plan'],
  ['a reason based on a question still open', (r) => { r.layers[0].basedOn = ['Q-99']; }, 'language-runtime: question Q-99 is not in the plan'],
  ['a review for another plan', (r) => { r.planId = 'another-plan'; }, 'the stack review is for another-plan, not plant-care'],
  ['an impossible date', (r) => { r.facts[0].checkedAt = '2026-02-30'; }, '/facts/0/checkedAt: must be a real date'],
  ['a date in another format', (r) => { r.facts[0].checkedAt = '14/12/2026'; }, '/facts/0/checkedAt: must match'],
  ['a read time that is not a date-time', (r) => { r.standard.readAt = 'today'; }, '/standard/readAt: must be a date-time'],
  ['a fingerprint that is not SHA-256', (r) => { r.standard.sha256 = 'abc'; }, '/standard/sha256: must match'],
  ['a standard file with a control character', (r) => { r.standard.file = '~/.codex/AGENTS.md\n'; }, '/standard/file: must match'],
];
const hidden = ['\u061c', '\u200b', '\u200c', '\u200d', '\ufeff', '\u00ad', '\u2060', '\u180e', '\u{e0001}'];
for (const char of hidden) {
  badReviews.push([`a standard file holding hidden U+${char.codePointAt(0).toString(16).padStart(4, '0')}`, (r) => { r.standard.file = `~/.codex/${char}AGENTS.md`; }, '/standard/file: holds a hidden or control character']);
  badReviews.push([`a source holding hidden U+${char.codePointAt(0).toString(16).padStart(4, '0')}`, (r) => { r.facts[0].source = `https://example.com/${char}x`; }, '/facts/0/source']);
}
const invisible = ['\u0085', '\u009f', '\u2028', '\u2029', '\u200e', '\u200f', '\u202a', '\u202e', '\u2066', '\u2069'];
for (const char of invisible) {
  badReviews.push([`a source holding U+${char.codePointAt(0).toString(16).padStart(4, '0')}`, (r) => { r.facts[0].source = `https://evil.example/${char}moc.elgoog`; }, '/facts/0/source: must match']);
  badReviews.push([`a standard file holding U+${char.codePointAt(0).toString(16).padStart(4, '0')}`, (r) => { r.standard.file = `~/.codex/${char}AGENTS.md`; }, '/standard/file: must match']);
}
badReviews.push(['a source with a non-ASCII host', (r) => { r.facts[0].source = 'https://exämple.com'; }, '/facts/0/source: must match']);
badReviews.push(['a layer label that is not its layer, in the review and the output alike', (r) => { r.layers[1].label = 'Frontend or mobile'; }, 'backend: its label must be "Backend"']);
for (const scheme of ['https://learn.microsoft.com@evil.example/', 'https://user:pw@example.com/', 'https://evil.example\\@learn.microsoft.com/', 'https://evil.example\\learn.microsoft.com', 'https://#x', 'https:///path', 'https://?q', 'https://:443/', 'https://localhost/', 'https://exa_mple.com/', 'http://example.com', 'javascript:alert(1)', 'https://exa mple.com', 'https://example.com/"x', "https://example.com/'x", 'https://example.com/<x>', 'https://example.com/\u0007', 'https://example.com/\u007f', 'ftp://example.com', 'https://']) {
  badReviews.push([`a source ${JSON.stringify(scheme)}`, (r) => { r.facts[0].source = scheme; }, '/facts/0/source: ']);
}

for (const [name, edit, reason] of badReviews) {
  test(`a stack review is refused when ${name}`, () => {
    const problems = problemsOf(change(edit));
    assert.ok(problems.some((p) => p.includes(reason)), `expected "${reason}" in:\n${problems.join('\n')}`);
  });
}

test('the output parts must be the nine layers with their labels, in order, so Simon can comment on one row', () => {
  for (const [name, edit] of [
    ['a part missing', (o) => o.parts.pop()],
    ['parts out of order', (o) => o.parts.reverse()],
    ['a label that differs from the layer', (o) => { o.parts[0].label = 'Language'; }],
    ['a part id that is not a layer', (o) => { o.parts[0].id = 'language'; }],
  ]) {
    const other = structuredClone(output);
    edit(other);
    assert.ok(stackReviewProblems(good, plan, other).some((p) => p.includes('the output parts must be the nine layers')), name);
  }
});

test('a source with a port, path, query, fragment or percent-encoding is accepted', () => {
  for (const source of ['https://example.com', 'https://example.com:8443/a/b?x=1&y=%C3%A9#part', 'https://sub.example-site.co.uk/path_(1)/~x']) {
    assert.deepEqual(problemsOf(change((r) => { r.facts[0].source = source; })), [], source);
  }
});

test('the output must be the plan\'s S5 stack review, and a missing one is a problem, not a crash', () => {
  assert.deepEqual(stackReviewProblems(good, plan, undefined), ['the stack review has no output in the plan']);
  for (const [name, edit, reason] of [
    ['another kind', (o) => { o.kind = 'document'; }, 'the stack review output must be of kind stackReview'],
    ['another step', (o) => { o.step = 'S7'; }, 'the stack review output belongs to S5'],
    ['another file', (o) => { o.file = 'review.json'; }, 'the stack review output file must be stack-review.json'],
  ]) {
    const other = structuredClone(output);
    edit(other);
    assert.ok(stackReviewProblems(good, plan, other).some((p) => p.includes(reason)), name);
  }
});

test('a wrong label is refused even when the review and the output agree on it', () => {
  const review = change((r) => { r.layers[1].label = 'Frontend or mobile'; });
  const other = structuredClone(output);
  other.parts[1].label = 'Frontend or mobile';
  const problems = stackReviewProblems(review, plan, other);
  assert.ok(problems.some((p) => p.includes('backend: its label must be "Backend"')), problems.join('\n'));
  assert.ok(problems.some((p) => p.includes('the output parts must be the nine layers')), problems.join('\n'));
});

test('a standard file in another folder or with non-ASCII letters is accepted', () => {
  assert.deepEqual(problemsOf(change((r) => { r.standard.file = '/Users/zoë/instructions/AGENTS.md'; })), []);
});

test('a question left for later cannot be what a reason is based on', () => {
  const later = structuredClone(plan);
  later.questions.find((q) => q.id === 'Q-07').status = 'later';
  assert.ok(stackReviewProblems(good, later, output).some((p) => p.includes('language-runtime: question Q-07 is not answered')));
});

// Limits (boundary rule c): every string and every list in the schema has a limit, and a value over it is refused.
function walk(node, at, visit) {
  const resolved = node.$ref ? schema.$defs[node.$ref.split('/').pop()] : node;
  visit(resolved, at);
  for (const [key, child] of Object.entries(resolved.properties ?? {})) walk(child, `${at}/${key}`, visit);
  if (resolved.items) walk(resolved.items, `${at}/*`, visit);
  for (const option of resolved.oneOf ?? []) walk(option, at, visit);
}

test('every string in the schema has a length limit or a fixed set of values, and every list a maximum', () => {
  const unbounded = [];
  walk(schema, '', (node, at) => {
    const types = [].concat(node.type ?? []);
    if (types.includes('string') && node.maxLength === undefined && !node.enum && node.const === undefined) unbounded.push(`${at} (string)`);
    if (types.includes('array') && node.maxItems === undefined) unbounded.push(`${at} (list)`);
  });
  assert.deepEqual(unbounded, []);
});

function leaves(value, at = '') {
  if (Array.isArray(value)) return [[at, value], ...value.flatMap((v, i) => leaves(v, `${at}/${i}`))];
  if (value && typeof value === 'object') return Object.entries(value).flatMap(([k, v]) => leaves(v, `${at}/${k}`));
  return [[at, value]];
}
const setAt = (root, at, next) => { const keys = at.split('/').slice(1); const last = keys.pop(); keys.reduce((o, k) => o[k], root)[last] = next; };

test('every string and list in a review is refused once it is over its limit', () => {
  const review = change((r) => { r.standardChanges = [{ layer: 'frontend-mobile', proposal: 'Drop Next.js' }]; });
  for (const [at, value] of leaves(review)) {
    if (typeof value !== 'string' && !Array.isArray(value)) continue;
    const over = typeof value === 'string' ? 'x'.repeat(5000) : Array.from({ length: 501 }, () => structuredClone(value[0] ?? 'Q-01'));
    const problems = validate(schema, change((r) => { r.standardChanges = structuredClone(review.standardChanges); setAt(r, at, over); }));
    assert.ok(problems.some((p) => p.startsWith(`${at}:`)), `${at} over its limit is not refused`);
  }
});

test('the rules never crash on a field missing or of the wrong type, and a malformed output is a problem', () => {
  const review = change((r) => { r.standardChanges = [{ layer: 'frontend-mobile', proposal: 'Drop Next.js' }]; });
  const paths = [...leaves(review).map(([at]) => at), ...['', '/standard', '/layers/0', '/layers/0/alternatives/0', '/facts/0', '/standardChanges/0'].filter(Boolean)];
  for (const at of new Set(paths)) {
    for (const wrong of [undefined, null, 7, 'text', {}, []]) {
      const broken = structuredClone(review);
      setAt(broken, at, wrong);
      assert.doesNotThrow(() => stackReviewProblems(broken, plan, output), `${at} = ${JSON.stringify(wrong)}`);
    }
  }
  for (const wrong of [null, 7, 'review', [], {}]) assert.doesNotThrow(() => stackReviewProblems(wrong, plan, output), JSON.stringify(wrong));
  for (const brokenOutput of [{}, { ...output, parts: null }, { ...output, parts: [null] }, { ...output, parts: 'x' }]) {
    let problems;
    assert.doesNotThrow(() => { problems = stackReviewProblems(review, plan, brokenOutput); });
    assert.ok(problems.length > 0, JSON.stringify(brokenOutput));
  }
});

test('the contract docs describe the file, its schema, its limit and how readers show it', () => {
  const state = readFileSync(path.join(repo, 'docs/contracts/plan-state.md'), 'utf8');
  assert.match(state, /\| An output file \|[^\n]*\[`stack-review\.schema\.json`\]\(stack-review\.schema\.json\)[^\n]*\| 1 MiB \|/);
  const doc = readFileSync(path.join(repo, 'docs/contracts/stack-review.md'), 'utf8');
  for (const needed of ['stack-review.json', 'stackReviewProblems', 'TCH-02', 'as text', '~/.codex/AGENTS.md']) assert.ok(doc.includes(needed), needed);
});

// APB3, APB5: the shared table the backend's StackReviewRules runs too, so both refuse the same reviews in the same words.
const pointerSet = (root, pointer, value) => {
  const keys = pointer.split('/').slice(1);
  const last = keys.pop();
  keys.reduce((node, key) => node[key], root)[last] = value;
};

test('APB3 APB5: every shared stack review case gets the first problem it names, or none, after the schema accepts it', () => {
  const { cases } = read('test/fixtures/plan/stack-review-cases.json');
  assert.ok(cases.length > 0);
  for (const c of cases) {
    const review = structuredClone(good);
    const forOutput = structuredClone(output);
    for (const [pointer, value] of c.review ?? []) pointerSet(review, pointer, value);
    for (const [pointer, value] of c.output ?? []) pointerSet(forOutput, pointer, value);
    assert.deepEqual(validate(schema, review), [], `${c.name}: every shared case passes the schema`);
    assert.equal(stackReviewProblems(review, plan, forOutput)[0] ?? null, c.problem, c.name);
  }
});

test('APB13: the docs say approvals are given only in the Plan tab, how the tab reads a review, and how comments are named', () => {
  const prd = readFileSync(path.join(repo, 'docs/plan/PRD.md'), 'utf8');
  const row = (id) => prd.split('\n').find((line) => line.startsWith(`| ${id} |`)) ?? '';
  assert.match(row('WF-05'), /only in the Plan tab/);
  assert.doesNotMatch(row('WF-05'), /terminal/);
  assert.doesNotMatch(row('PUI-04'), /approves it in the|its terminal is there for anything else/);
  const state = readFileSync(path.join(repo, 'docs/contracts/plan-state.md'), 'utf8');
  assert.match(state, /`GET \/api\/plans\/\{id\}\/outputs\/\{output\}`/);
  assert.match(state, /comment-<at, digits only>-<8 random hex digits>\.json/);
  assert.match(state, /at most one decision/);
});
