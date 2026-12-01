import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const ROOT = fileURLToPath(new URL('../..', import.meta.url));
const REQUIRED = JSON.parse(readFileSync(path.join(ROOT, '.github/required-checks.json'), 'utf8'));

test('exactly the five standard required checks are configured', () => {
  assert.deepEqual([...REQUIRED].sort(), [
    'Branch Name', 'CI Required', 'Codex Review', 'PR Title (Conventional Commits)', 'Security Audit Required',
  ]);
});

function run(existing, env = { REPO_ADMIN_TOKEN: 'fake', GITHUB_REPOSITORY: 'test/test' }) {
  const temp = mkdtempSync(path.join(os.tmpdir(), 'switchboard-ruleset-'));
  try {
    const loader = path.join(temp, 'fake.mjs');
    writeFileSync(loader, `
      const existing = ${JSON.stringify(existing)};
      globalThis.fetch = async (url, options = {}) => {
        if (options.method && options.method !== 'GET') {
          console.log('SAVED=' + options.method + ' ' + options.body);
          return Response.json({});
        }
        if (url.includes('?')) return Response.json(existing ? [{ id: 7, name: 'Switchboard required checks' }] : []);
        return Response.json(existing);
      };
    `);
    const result = spawnSync(process.execPath, ['--import', loader, '.github/scripts/ensure-codex-ruleset.mjs'],
      { cwd: ROOT, encoding: 'utf8', env: { PATH: process.env.PATH, ...env } });
    const saved = result.stdout.split('\n').find((line) => line.startsWith('SAVED='));
    const [method, ...body] = saved ? saved.slice(6).split(' ') : [];
    return { status: result.status, stderr: result.stderr, method, payload: saved ? JSON.parse(body.join(' ')) : null };
  } finally {
    rmSync(temp, { recursive: true, force: true });
  }
}

test('creation requires every configured check on main with strict policy and no bypass', () => {
  const { status, stderr, method, payload } = run(null);
  assert.equal(status, 0, stderr);
  assert.equal(method, 'POST');
  assert.deepEqual(payload.conditions.ref_name.include, ['refs/heads/main']);
  assert.equal(payload.enforcement, 'active');
  assert.deepEqual(payload.bypass_actors, []);
  const checks = payload.rules.find((rule) => rule.type === 'required_status_checks').parameters;
  assert.deepEqual(checks.required_status_checks.map((c) => c.context), REQUIRED);
  assert.equal(checks.strict_required_status_checks_policy, true);
  for (const type of ['deletion', 'non_fast_forward']) assert.ok(payload.rules.some((rule) => rule.type === type), type);
  const pr = payload.rules.find((rule) => rule.type === 'pull_request');
  assert.equal(pr?.parameters.required_approving_review_count, 0, 'sole maintainer merges own PRs; changes still need a PR');
});

test('update keeps unrelated rules and replaces retired checks', () => {
  const { status, stderr, method, payload } = run({
    bypass_actors: [],
    rules: [
      { type: 'pull_request', parameters: { required_approving_review_count: 0 } },
      { type: 'required_status_checks', parameters: { required_status_checks: [{ context: 'Retired Check' }] } },
    ],
  });
  assert.equal(status, 0, stderr);
  assert.equal(method, 'PUT');
  assert.ok(payload.rules.some((rule) => rule.type === 'pull_request'));
  const contexts = payload.rules.find((rule) => rule.type === 'required_status_checks').parameters.required_status_checks;
  assert.deepEqual(contexts.map((c) => c.context), REQUIRED);
});

test('a missing admin token fails before any request', () => {
  const { status, method } = run(null, { GITHUB_REPOSITORY: 'test/test' });
  assert.notEqual(status, 0);
  assert.equal(method, undefined);
});
