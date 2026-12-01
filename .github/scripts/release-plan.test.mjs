import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { nextVersion, parseChangeset, releaseNotes } from './release-plan.mjs';

const SCRIPT = fileURLToPath(new URL('./release-plan.mjs', import.meta.url));

test('changeset front matter gives the bump and the body gives the note', () => {
  assert.deepEqual(parseChangeset('---\n"switchboard": minor\n---\n\nShow sub-agents.\n'), { bump: 'minor', note: 'Show sub-agents.' });
});

test('a changeset without a valid bump is rejected', () => {
  assert.throws(() => parseChangeset('---\n"switchboard": huge\n---\nNote.\n'), /bump/);
  assert.throws(() => parseChangeset('No front matter.'), /front matter/);
  assert.throws(() => parseChangeset('---\n"switchboard": patch\n---\n   \n'), /empty/);
});

test('the largest bump wins and resets lower parts', () => {
  assert.equal(nextVersion(null, ['patch']), '0.0.1');
  assert.equal(nextVersion('1.2.3', ['patch', 'minor']), '1.3.0');
  assert.equal(nextVersion('1.2.3', ['minor', 'major', 'patch']), '2.0.0');
});

test('notes are grouped by bump, largest first, and empty groups are left out', () => {
  const notes = releaseNotes([
    { bump: 'patch', note: 'Fix A.' },
    { bump: 'minor', note: 'Add B.' },
    { bump: 'patch', note: 'Fix C.\nSecond line.' },
  ]);
  assert.equal(notes, '## Minor changes\n\n- Add B.\n\n## Patch changes\n\n- Fix A.\n- Fix C.\n  Second line.\n');
});

function git(dir, ...args) {
  return execFileSync('git', args, { cwd: dir, encoding: 'utf8' }).trim();
}

function repo() {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'switchboard-release-'));
  git(dir, 'init', '-q', '-b', 'main');
  git(dir, 'config', 'user.name', 'test');
  git(dir, 'config', 'user.email', 'test@example.com');
  git(dir, 'config', 'commit.gpgsign', 'false');
  git(dir, 'config', 'tag.gpgsign', 'false');
  mkdirSync(path.join(dir, '.changeset'));
  writeFileSync(path.join(dir, '.changeset', 'README.md'), '# Changesets\n');
  git(dir, 'add', '.');
  git(dir, 'commit', '-q', '-m', 'init');
  return dir;
}

function addChangeset(dir, name, bump, note) {
  writeFileSync(path.join(dir, '.changeset', `${name}.md`), `---\n"switchboard": ${bump}\n---\n${note}\n`);
  git(dir, 'add', '.');
  git(dir, 'commit', '-q', '-m', name);
}

function plan(dir, expectedSha = git(dir, 'rev-parse', 'HEAD')) {
  const result = spawnSync(process.execPath, [SCRIPT, expectedSha], { cwd: dir, encoding: 'utf8' });
  return { status: result.status, stderr: result.stderr, plan: result.status === 0 ? JSON.parse(result.stdout) : null };
}

test('no pending changesets: no release', () => {
  const dir = repo();
  try {
    assert.deepEqual(plan(dir).plan, { release: false, reason: 'no pending changesets' });
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('two pending notes produce one release containing both', () => {
  const dir = repo();
  try {
    addChangeset(dir, 'one', 'patch', 'Fix one.');
    addChangeset(dir, 'two', 'minor', 'Add two.');
    const { plan: result } = plan(dir);
    assert.equal(result.release, true);
    assert.equal(result.tag, 'v0.1.0');
    assert.equal(result.tagExists, false);
    assert.equal(result.notes, '## Minor changes\n\n- Add two.\n\n## Patch changes\n\n- Fix one.\n');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('only notes added since the latest tag are pending', () => {
  const dir = repo();
  try {
    addChangeset(dir, 'one', 'minor', 'Add one.');
    git(dir, 'tag', '-a', 'v0.1.0', '-m', 'v0.1.0');
    addChangeset(dir, 'two', 'patch', 'Fix two.');
    const { plan: result } = plan(dir);
    assert.equal(result.tag, 'v0.1.1');
    assert.equal(result.notes, '## Patch changes\n\n- Fix two.\n');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('retry after tagging but before publication reuses the same tag and notes', () => {
  const dir = repo();
  try {
    addChangeset(dir, 'one', 'minor', 'Add one.');
    const first = plan(dir).plan;
    git(dir, 'tag', '-a', first.tag, '-m', first.tag);
    const retry = plan(dir).plan;
    assert.equal(retry.release, true);
    assert.equal(retry.tag, first.tag);
    assert.equal(retry.tagExists, true);
    assert.equal(retry.notes, first.notes);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a checkout that is not the validated commit is refused', () => {
  const dir = repo();
  try {
    addChangeset(dir, 'one', 'patch', 'Fix one.');
    const result = plan(dir, 'b'.repeat(40));
    assert.equal(result.status, 1);
    assert.match(result.stderr, /does not match the validated commit/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('an existing tag for the next version on another commit is refused', () => {
  const dir = repo();
  try {
    git(dir, 'tag', '-a', 'v0.0.9', '-m', 'old');
    git(dir, 'switch', '-q', '-c', 'side');
    addChangeset(dir, 'side', 'minor', 'Side work.');
    git(dir, 'tag', '-a', 'v0.1.0', '-m', 'unreachable from main');
    git(dir, 'switch', '-q', 'main');
    addChangeset(dir, 'one', 'minor', 'Add one.');
    const result = plan(dir);
    assert.equal(result.status, 1);
    assert.match(result.stderr, /already exists on another commit/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
