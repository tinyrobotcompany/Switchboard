import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { workflowProblems } from './check-workflow-security.mjs';

const SCRIPT = fileURLToPath(new URL('./check-workflow-security.mjs', import.meta.url));
const SHA = 'a'.repeat(40);

const good = `name: X
on: push
permissions:
  contents: read
jobs:
  a:
    runs-on: ubuntu-24.04
    steps:
      - uses: actions/checkout@${SHA} # v6.0.0
      - uses: ./.github/actions/local
      - run: echo "uses: not/an-action@v1"
`;

test('pinned actions, local actions and top-level permissions pass', () => {
  assert.deepEqual(workflowProblems('x.yaml', good), []);
});

test('tag, branch and short-SHA references are reported with their line', () => {
  const text = good.replace(`actions/checkout@${SHA} # v6.0.0`, 'actions/checkout@v6')
    + `      - uses: a/b@main\n      - uses: a/c@${SHA.slice(1)}\n      - uses: docker://alpine:3\n`;
  assert.deepEqual(workflowProblems('x.yaml', text), [
    'x.yaml:9 action is not pinned to a full commit SHA: actions/checkout@v6',
    'x.yaml:12 action is not pinned to a full commit SHA: a/b@main',
    `x.yaml:13 action is not pinned to a full commit SHA: a/c@${SHA.slice(1)}`,
    'x.yaml:14 action is not pinned to a full commit SHA: docker://alpine:3',
  ]);
});

test('a workflow without top-level permissions is reported', () => {
  const text = good.replace('permissions:\n  contents: read\n', '');
  assert.deepEqual(workflowProblems('x.yaml', text), ['x.yaml declares no top-level permissions']);
});

test('write-all and read-all are rejected in favour of explicit scopes', () => {
  for (const value of ['write-all', 'read-all']) {
    const text = good.replace('permissions:\n  contents: read\n', `permissions: ${value}\n`);
    assert.deepEqual(workflowProblems('x.yaml', text), [`x.yaml uses broad permissions: ${value}`]);
  }
});

function withWorkflows(files, check) {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'switchboard-workflows-'));
  try {
    mkdirSync(path.join(dir, 'wf'));
    for (const [name, text] of Object.entries(files)) writeFileSync(path.join(dir, 'wf', name), text);
    check(spawnSync(process.execPath, [SCRIPT, path.join(dir, 'wf')], { encoding: 'utf8' }));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

test('command passes a clean directory and reports the count', () => {
  withWorkflows({ 'a.yaml': good, 'b.yml': good }, (result) => {
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.stdout, /2 workflows checked/);
  });
});

test('command fails and lists every problem', () => {
  withWorkflows({ 'a.yaml': good.replace(`@${SHA} # v6.0.0`, '@v6') }, (result) => {
    assert.equal(result.status, 1);
    assert.match(result.stderr, /a\.yaml:9 action is not pinned/);
  });
});

test('command fails when there are no workflows to check', () => {
  withWorkflows({}, (result) => assert.equal(result.status, 1));
});

test('broad permissions inside a job are reported too', () => {
  const text = good.replace('    runs-on: ubuntu-24.04\n', '    runs-on: ubuntu-24.04\n    permissions: write-all\n');
  assert.deepEqual(workflowProblems('x.yaml', text), ['x.yaml:8 uses broad permissions: write-all']);
});

test('uses: must open its step, so a pin-only bump stays exempt from changesets', () => {
  const text = good.replace(`      - uses: actions/checkout@${SHA} # v6.0.0\n`, `      - id: checkout\n        uses: actions/checkout@${SHA} # v6.0.0\n`);
  assert.deepEqual(workflowProblems('x.yaml', text), [
    'x.yaml:10 put uses: on the first line of its step (- uses: ...) so action bumps are recognised',
  ]);
});

test('a workflow the action-bump exemption cannot parse is reported', () => {
  const text = good.replace('jobs:\n', '# Every step opens with "- uses:" so Dependabot pin bumps need no changeset.\njobs:\n');
  assert.deepEqual(workflowProblems('x.yaml', text), [
    'x.yaml cannot be parsed by action-version-only.mjs (unclosed quote?), so action bumps would need a changeset',
  ]);
});

test('every repository workflow stays exempt when Dependabot bumps all its pins', async () => {
  const { readdirSync, readFileSync } = await import('node:fs');
  const { normalized } = await import('./action-version-only.mjs');
  const directory = fileURLToPath(new URL('../workflows/', import.meta.url));
  const files = readdirSync(directory).filter((file) => /\.ya?ml$/.test(file));
  assert.ok(files.length > 0);
  for (const file of files) {
    const original = readFileSync(path.join(directory, file), 'utf8');
    const bumped = original.replace(/@[0-9a-f]{40} # v(\d+)\.(\d+)\.(\d+)/g, (_, a, b, c) => `@${'f'.repeat(40)} # v${a}.${b}.${Number(c) + 1}`);
    assert.notEqual(normalized(original), null, `${file} cannot be parsed`);
    assert.equal(normalized(bumped), normalized(original), `${file}: a pin-only bump must be recognised`);
  }
});

test('a job that can write code-scanning results runs no repository code', () => {
  const text = good.replace('    runs-on: ubuntu-24.04\n', '    runs-on: ubuntu-24.04\n    permissions:\n      security-events: write\n');
  assert.deepEqual(workflowProblems('x.yaml', text), [
    'x.yaml job a has security-events: write and runs repository code (run:); move run steps to a read-only job',
  ]);
});

test('every repository workflow keeps write-permission jobs free of run steps', () => {
  const directory = fileURLToPath(new URL('../workflows/', import.meta.url));
  const problems = readdirSync(directory).filter((file) => /\.ya?ml$/.test(file))
    .flatMap((file) => workflowProblems(file, readFileSync(path.join(directory, file), 'utf8')));
  assert.deepEqual(problems, []);
});
