import assert from 'node:assert/strict';
import test from 'node:test';
import { sanitiseJsonl, sanitiseText } from './sanitise-fixtures.mjs';

const options = {
  home: '/Users/somebody',
  replacements: [['/Users/somebody/work/scratch/demo-project', '/Users/example/demo-project']],
  maxString: 40,
};

test('specific replacements win, then any home path becomes /Users/example', () => {
  const text = 'cd /Users/somebody/work/scratch/demo-project && cat /Users/somebody/.claude/CLAUDE.md';
  assert.equal(sanitiseText(text, options), 'cd /Users/example/demo-project && cat /Users/example/.claude/CLAUDE.md');
});

test('Claude project folder names derived from paths are rewritten too', () => {
  assert.equal(sanitiseText('-Users-somebody-work-scratch-demo-project/x', options), '-Users-example-demo-project/x');
});

test('e-mail addresses become demo@example.com', () => {
  assert.equal(sanitiseText('mail a.b+c@hotmail.com or x@corp.example.org', options), 'mail demo@example.com or demo@example.com');
});

test('account and organisation identifiers are zeroed by key, at any depth', () => {
  const line = JSON.stringify({ accountUuid: 'aaaa', nested: { organizationUuid: 'bbbb', creator_account_id: 'cccc', creator_user_id: 'dddd' }, sessionId: 'keep' });
  const out = JSON.parse(sanitiseJsonl(line, options));
  assert.equal(out.accountUuid, '00000000-0000-0000-0000-000000000000');
  assert.equal(out.nested.organizationUuid, '00000000-0000-0000-0000-000000000000');
  assert.equal(out.nested.creator_account_id, '00000000-0000-0000-0000-000000000000');
  assert.equal(out.nested.creator_user_id, '00000000-0000-0000-0000-000000000000');
  assert.equal(out.sessionId, 'keep');
});

test('very long strings are elided with their length, short ones kept', () => {
  const line = JSON.stringify({ system: 'x'.repeat(100), short: 'fine' });
  assert.deepEqual(JSON.parse(sanitiseJsonl(line, options)), { system: '[elided 100 characters]', short: 'fine' });
});

test('every output line is valid JSON, blank lines are dropped and the line count is kept', () => {
  const input = `${JSON.stringify({ a: '/Users/somebody/x' })}\n\n${JSON.stringify({ b: [1, { c: 'q@r.com' }] })}\n`;
  const out = sanitiseJsonl(input, options).trimEnd().split('\n');
  assert.equal(out.length, 2);
  assert.deepEqual(out.map((l) => JSON.parse(l)), [{ a: '/Users/example/x' }, { b: [1, { c: 'demo@example.com' }] }]);
});

test('sanitising twice changes nothing more', () => {
  const input = JSON.stringify({ p: '/Users/somebody/work/scratch/demo-project', e: 'me@hotmail.com', accountUuid: 'z', long: 'y'.repeat(90) });
  const once = sanitiseJsonl(input, options);
  assert.equal(sanitiseJsonl(once, options), once);
});

test('an unparseable line is refused rather than passed through', () => {
  assert.throws(() => sanitiseJsonl('{not json', options), /line 1/);
});

test('shallow line types keep top-level scalars and the payload type, eliding nested content', () => {
  const lines = [
    JSON.stringify({ type: 'attachment', uuid: 'u1', attachment: { skills: ['a', 'b'] }, isSidechain: false }),
    JSON.stringify({ type: 'response_item', timestamp: 't', payload: { type: 'additional_tools', tools: [{ name: 'x' }] } }),
    JSON.stringify({ type: 'assistant', message: { content: [{ type: 'text', text: 'kept' }] } }),
  ].join('\n');
  const out = sanitiseJsonl(lines, { ...options, shallow: ['attachment', 'response_item/additional_tools'] }).trimEnd().split('\n').map((l) => JSON.parse(l));
  assert.deepEqual(out[0], { type: 'attachment', uuid: 'u1', attachment: '[elided]', isSidechain: false });
  assert.deepEqual(out[1], { type: 'response_item', timestamp: 't', payload: { type: 'additional_tools', elided: true } });
  assert.deepEqual(out[2].message.content[0].text, 'kept');
});

test('unzeroed identifiers are found under every sensitive key, at any depth', async () => {
  const { ID_KEYS, unzeroedIds } = await import('./sanitise-fixtures.mjs');
  assert.deepEqual([...ID_KEYS].sort(), ['accountUuid', 'account_uuid', 'creator_account_id', 'creator_user_id', 'organizationUuid', 'organization_uuid']);
  const zero = '00000000-0000-0000-0000-000000000000';
  const value = { account_uuid: 'a', nested: [{ organization_uuid: 'b' }, { accountUuid: zero }], creator_user_id: 'c', other: 'd' };
  assert.deepEqual(unzeroedIds(value).sort(), ['account_uuid', 'creator_user_id', 'organization_uuid']);
  assert.deepEqual(unzeroedIds(JSON.parse(sanitiseJsonl(JSON.stringify(value), options))), []);
});

test('account plan, credit and rate-limit state is elided at any depth', async () => {
  const { ACCOUNT_STATE_KEYS, unelidedAccountState } = await import('./sanitise-fixtures.mjs');
  assert.deepEqual([...ACCOUNT_STATE_KEYS].sort(), ['balance', 'credits', 'plan_type', 'quotaLimits', 'rate_limits']);
  const value = { payload: { info: { total: 1 }, rate_limits: { primary: { used_percent: 12 }, credits: { balance: '7' }, plan_type: 'prolite' } }, quotaLimits: { x: 1 } };
  assert.deepEqual(unelidedAccountState(value).sort(), ['quotaLimits', 'rate_limits']);
  const out = JSON.parse(sanitiseJsonl(JSON.stringify(value), options));
  assert.equal(out.payload.rate_limits, '[elided]');
  assert.equal(out.quotaLimits, '[elided]');
  assert.deepEqual(out.payload.info, { total: 1 });
  assert.deepEqual(unelidedAccountState(out), []);
});
