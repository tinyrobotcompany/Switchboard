import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { planProblems } from './plan-contracts.mjs';
import { validate } from './json-schema-lite.mjs';

// BA27: a demo plan waiting at A6, for Simon's test of the picker on the test server (docs/rules/BA-batch-approval.md).
const repo = fileURLToPath(new URL('../../', import.meta.url));
const script = path.join(repo, 'scripts', 'demo-a6-plan.mjs');
const planSchema = JSON.parse(readFileSync(path.join(repo, 'docs/contracts/plan-state.schema.json'), 'utf8'));
const scratch = () => mkdtempSync(path.join(process.env.TMPDIR ?? tmpdir(), 'demo-a6-'));

function run(args, home) {
  return spawnSync(process.execPath, [script, ...args], { encoding: 'utf8', env: { ...process.env, HOME: home } });
}

function files(folder) {
  const out = [];
  const walk = (dir, prefix) => {
    for (const name of readdirSync(dir, { withFileTypes: true })) {
      const rel = prefix ? `${prefix}/${name.name}` : name.name;
      if (name.isDirectory()) walk(path.join(dir, name.name), rel);
      else out.push(rel);
    }
  };
  walk(folder, '');
  return out.sort();
}

test('it writes a demo plan waiting at A6 and a demo standard-999 copy, and nothing else (BA27)', () => {
  const home = scratch();
  const state = path.join(home, 'test-state');
  const clone = path.join(home, 'clone');
  mkdirSync(clone);
  try {
    const result = run(['--state', state, '--repository', 'example/demo', '--folder', clone], home);
    assert.equal(result.status, 0, result.stderr);
    assert.deepEqual(files(state), ['plans/_workflows/standard-999.json', 'plans/a6-demo/backlog.json', 'plans/a6-demo/plan.json']);

    const plan = JSON.parse(readFileSync(path.join(state, 'plans/a6-demo/plan.json'), 'utf8'));
    const workflow = JSON.parse(readFileSync(path.join(state, 'plans/_workflows/standard-999.json'), 'utf8'));
    assert.deepEqual(validate(planSchema, plan), []);
    assert.deepEqual(planProblems(plan, workflow, readdirSync(path.join(state, 'plans/a6-demo'))), []);
    assert.deepEqual([plan.id, plan.workflow, plan.repository.name, plan.repository.path], ['a6-demo', { name: 'standard', version: 999 }, 'example/demo', clone]);
    assert.deepEqual([plan.waitingFor.kind, plan.waitingFor.step, plan.waitingFor.approval, plan.waitingFor.outputs], ['approval', 'S11', 'A6', ['backlog']]);
    assert.match(workflow.steps.find((s) => s.id === 'S11').does, /^Demo copy/); // It says it is a demo.
  } finally {
    rmSync(home, { recursive: true, force: true });
  }
});

test('running it again over its own demo copy is fine; a standard-999 it did not write is never replaced (BA27)', () => {
  const home = scratch();
  const state = path.join(home, 'test-state');
  try {
    assert.equal(run(['--state', state, '--repository', 'example/demo', '--folder', home], home).status, 0);
    rmSync(path.join(state, 'plans/a6-demo'), { recursive: true });
    assert.equal(run(['--state', state, '--repository', 'example/demo', '--folder', home], home).status, 0, 'its own copy may stay');

    rmSync(path.join(state, 'plans/a6-demo'), { recursive: true });
    const real = path.join(state, 'plans/_workflows/standard-999.json');
    writeFileSync(real, '{"name":"standard","version":4,"steps":[]}');
    const result = run(['--state', state, '--repository', 'example/demo', '--folder', home], home);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /standard-999\.json is not the demo copy/);
    assert.equal(readFileSync(real, 'utf8'), '{"name":"standard","version":4,"steps":[]}');
    assert.deepEqual(files(state), ['plans/_workflows/standard-999.json']);
  } finally {
    rmSync(home, { recursive: true, force: true });
  }
});

test('without --state it writes into Switchboard\'s own state folder, which may be a link (BA27)', () => {
  const home = scratch();
  const clone = path.join(home, 'clone');
  mkdirSync(clone);
  try {
    const real = path.join(home, 'elsewhere');
    mkdirSync(real);
    symlinkSync(real, path.join(home, '.switchboard'));
    const result = run(['--repository', 'example/demo', '--folder', clone], home);
    assert.equal(result.status, 0, result.stderr);
    assert.deepEqual(files(real), ['plans/_workflows/standard-999.json', 'plans/a6-demo/backlog.json', 'plans/a6-demo/plan.json']);
    // A real plan or a real workflow copy beside it is never touched.
    const again = run(['--repository', 'example/demo', '--folder', clone], home);
    assert.notEqual(again.status, 0);
    assert.match(again.stderr, /a6-demo is already there/);
  } finally {
    rmSync(home, { recursive: true, force: true });
  }
});

test('bad arguments, or a demo plan already there, write nothing (BA27)', () => {
  const home = scratch();
  const state = path.join(home, 'test-state');
  try {
    for (const args of [
      [],
      ['--state', state, '--repository', 'not a name', '--folder', home],
      ['--state', state, '--repository', '-x/y', '--folder', home],
      ['--state', state, '--repository', 'example/demo'],
      ['--state', state, '--repository', 'example/demo', '--folder', path.join(home, 'missing')],
    ]) {
      const result = run(args, home);
      assert.notEqual(result.status, 0, args.join(' '));
      assert.match(result.stderr, /^(?:Usage: |.*not a repository|.*not a folder)/m);
    }
    assert.equal(files(home).filter((f) => f.startsWith('test-state')).length, 0);

    assert.equal(run(['--state', state, '--repository', 'example/demo', '--folder', home], home).status, 0);
    const before = readFileSync(path.join(state, 'plans/a6-demo/plan.json'), 'utf8');
    const again = run(['--state', state, '--repository', 'example/other', '--folder', home], home);
    assert.notEqual(again.status, 0);
    assert.match(again.stderr, /a6-demo is already there/);
    assert.equal(readFileSync(path.join(state, 'plans/a6-demo/plan.json'), 'utf8'), before);
  } finally {
    rmSync(home, { recursive: true, force: true });
  }
});

test('it runs nothing: no child process is used (BA27)', () => {
  assert.doesNotMatch(readFileSync(script, 'utf8'), /child_process|spawn|exec\(/);
});

test('a write that fails leaves no half-written demo plan behind (BA27, Codex review on #262)', () => {
  const home = scratch();
  const state = path.join(home, 'test-state');
  const workflows = path.join(state, 'plans', '_workflows');
  try {
    mkdirSync(workflows, { recursive: true });
    chmodSync(workflows, 0o500); // The demo copy cannot be written there.
    const result = run(['--state', state, '--repository', 'example/demo', '--folder', home], home);
    assert.notEqual(result.status, 0);
    assert.deepEqual(readdirSync(path.join(state, 'plans')), ['_workflows'], 'no a6-demo folder is left');
  } finally {
    chmodSync(workflows, 0o700);
    rmSync(home, { recursive: true, force: true });
  }
});
