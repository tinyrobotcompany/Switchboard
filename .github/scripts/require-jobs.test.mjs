import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { failedJobs } from './require-jobs.mjs';

const SCRIPT = fileURLToPath(new URL('./require-jobs.mjs', import.meta.url));

test('every child succeeded: nothing blocks', () => {
  assert.deepEqual(failedJobs({ scan: { result: 'success' }, codeql: { result: 'success' } }), []);
});

test('failed, cancelled and skipped children all block and are named', () => {
  const results = {
    scan: { result: 'failure' },
    codeql: { result: 'cancelled' },
    other: { result: 'skipped' },
    ok: { result: 'success' },
  };
  assert.deepEqual(failedJobs(results), ['scan (failure)', 'codeql (cancelled)', 'other (skipped)']);
});

test('an empty set of children blocks, so a gate can never pass vacuously', () => {
  assert.deepEqual(failedJobs({}), ['no child jobs were reported']);
});

function run(needs) {
  return spawnSync(process.execPath, [SCRIPT], { encoding: 'utf8', env: { ...process.env, NEEDS_JSON: needs } });
}

test('command exits 0 when every child succeeded', () => {
  const result = run(JSON.stringify({ scan: { result: 'success' } }));
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /every required child job succeeded/i);
});

test('command exits 1 and names the failing child', () => {
  const result = run(JSON.stringify({ scan: { result: 'failure' } }));
  assert.equal(result.status, 1);
  assert.match(result.stderr, /scan \(failure\)/);
});

test('command fails closed on unreadable input', () => {
  for (const bad of ['', 'not json', '[]', 'null']) assert.equal(run(bad).status, 1, `input ${JSON.stringify(bad)}`);
});
