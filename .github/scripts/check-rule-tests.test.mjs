// Every rule has a test (docs/rules/RT-rule-tests.md, Simon 2026-12-17): the hook refuses a commit when a rule in
// docs/rules/ has no test that names it. Fixture codes start with Z, reserved for these tests (RT17), so nothing here can
// count as a test of a real rule.
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { spawn, spawnSync } from 'node:child_process';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { checkRuleTests } from './check-rule-tests-core.mjs';

const SCRIPT = fileURLToPath(new URL('./check-rule-tests.mjs', import.meta.url));
const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const FIXTURES = { fixtures: true }; // Z codes allowed, only in these tests (RT17).
// The command line never allows Z codes, so its fixtures build a code at run time: no real ID is ever written here.
const AB = ['A', 'B'].join('');

/** A throwaway repository: { 'docs/rules/ZQ-x.md': text, ... }. */
function repo(files) {
  const root = mkdtempSync(path.join(tmpdir(), 'rule-tests-'));
  for (const [name, text] of Object.entries(files)) {
    mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
    writeFileSync(path.join(root, name), text);
  }
  return root;
}
/** Runs `run` in a throwaway repository and removes it afterwards, once `run` has finished (also when it is async). */
function inRepo(files, run) {
  const root = repo(files);
  const remove = () => rmSync(root, { recursive: true, force: true });
  let result;
  try {
    result = run(root);
  } catch (error) {
    remove();
    throw error;
  }
  if (result instanceof Promise) return result.finally(remove);
  remove();
  return result;
}
const check = (files) => inRepo(files, (root) => checkRuleTests(root, FIXTURES));
const rules = (...ids) => `# ZQ\n\n${ids.map((id) => `- ${id} a rule.`).join('\n')}\n`;
const RULES = 'docs/rules/ZQ-flow.md';
const TEST = 'frontend/__tests__/a.test.tsx';
const untested = (id, line = 3, file = RULES) => `${file}:${line}: ${id} has no test that names it`;

test('RT1: a rule with no test fails, naming its file, line and ID; a rule with a test passes', () => {
  assert.deepEqual(check({ [RULES]: rules('ZQ1', 'ZQ2'), [TEST]: "test('x (ZQ1)')" }), [untested('ZQ2', 4)]);
  assert.deepEqual(check({ [RULES]: rules('ZQ1'), [TEST]: "test('x (ZQ1)')" }), []);
});

for (const [where, counts] of [
  ['frontend/__tests__/plan.test.tsx', true],
  ['frontend/__tests__/nested/helpers.ts', true],
  ['backend/Switchboard.Api.Tests/Plans/PlanTests.cs', true],
  ['.github/scripts/x.test.mjs', true],
  ['.github/scripts/x.test.sh', true],
  ['scripts/tests/y.test.ts', true],
  ['scripts/y.test.js', true],
  ['frontend/__tests__/fixture.json', false],
  ['frontend/__tests__/notes.md', false],
  ['backend/Switchboard.Api.Tests/data.txt', false],
  ['docs/rules/README.md', false],
  ['docs/PRD.md', false],
  ['frontend/app/_plan/AnswerForm.tsx', false],
  ['backend/Switchboard.Api/Plans/PlanView.cs', false],
]) {
  test(`RT2: a mention in ${where} ${counts ? 'counts' : 'never counts'}`, () => {
    assert.deepEqual(check({ [RULES]: rules('ZQ1'), [where]: '// ZQ1' }), counts ? [] : [untested('ZQ1')]);
  });
}

for (const skipped of ['.git', '.artifacts', '.worktrees', 'node_modules', 'bin', 'obj', '.next', 'out', 'TestResults']) {
  test(`RT16: nothing under ${skipped}/ is read, at any depth`, () => {
    assert.deepEqual(check({ [RULES]: rules('ZQ1'), [`${skipped}/x/__tests__/a.test.ts`]: '// ZQ1', [`backend/A.Tests/${skipped}/b.test.ts`]: '// ZQ1' }), [untested('ZQ1')]);
  });
}

test('RT16: inside docs/rules/, something that is not a file or folder fails instead of being skipped', () => {
  inRepo({ [RULES]: rules('ZQ1'), [TEST]: '// ZQ1' }, (root) => {
    assert.equal(spawnSync('mkfifo', [path.join(root, 'docs/rules/pipe')]).status, 0);
    assert.deepEqual(checkRuleTests(root, FIXTURES), ['docs/rules/pipe: is not a file']);
  });
});

test('RT2, RT16: build output under a *.Tests/ project is never read, however big', () => {
  assert.deepEqual(check({ [RULES]: rules('ZQ1'), [TEST]: '// ZQ1', 'backend/A.Tests/bin/Release/A.dll': 'x'.repeat(2 * 1024 * 1024), 'backend/A.Tests/data.bin': 'x'.repeat(2 * 1024 * 1024) }), []);
});

for (const [text, found] of [['(ZQ1)', true], ['ZQ1,', true], ['ZQ1', true], ['ZQ1.', true], ['ZQ10', false], ['xZQ1', false], ['ZQ1a', false], ['ZQ1_', false], ['zq1', false]]) {
  test(`RT3, RT13: "${text}" ${found ? 'names' : 'does not name'} ZQ1`, () => {
    assert.deepEqual(check({ [RULES]: rules('ZQ1'), [TEST]: `test('${text}')` }), found ? [] : [untested('ZQ1')]);
  });
}

for (const name of ['Z-flow.md', 'ZQRST-flow.md', 'zq-flow.md', 'flow.md', 'ZQ_flow.md', 'ZQ-.md', 'ZQ-flow.MD', 'ZQ-flow.Md', 'ZQ-flow.txt', 'ZQ-flow', 'sub/ZQ-flow.md', 'sub/README.md', 'notes.txt',
  // RT16: inside docs/rules/ no folder name is skipped.
  ...['.git', '.artifacts', '.worktrees', 'node_modules', 'bin', 'obj', '.next', 'out', 'TestResults'].map((d) => `${d}/ZQ-flow.md`)]) {
  test(`RT4: a file named docs/rules/${name} is refused for its name`, () => {
    assert.deepEqual(check({ [`docs/rules/${name}`]: '- ZQ1 a rule.\n', [TEST]: '// ZQ1' }), [`docs/rules/${name}: the name is not <CODE>-<topic>.md`]);
  });
}

test('RT4: ZQRS-flow.md is accepted, and README.md declares nothing', () => {
  assert.deepEqual(check({ 'docs/rules/ZQRS-flow.md': '- ZQRS1 a rule.\n', [TEST]: '// ZQRS1' }), []);
  assert.deepEqual(check({ 'docs/rules/README.md': '# How\n\n- ZQ1 an example only.\n', [TEST]: '// nothing' }), []);
});

// RT5: every whole word made of the file's code and digits is a rule, whatever the Markdown around it.
for (const [form, line] of [
  ['a list item', '- ZQ2 a rule.'],
  ['a colon after it', '- ZQ2: a rule.'],
  ['a tab after it', '- ZQ2\ta rule.'],
  ['bold', '- **ZQ2** a rule.'],
  ['backticks', '- `ZQ2` a rule.'],
  ['a star bullet', '* ZQ2 a rule.'],
  ['a numbered item', '1. ZQ2 a rule.'],
  ['an indented item', '  - ZQ2 a rule.'],
  ['a quote', '> - ZQ2 a rule.'],
  ['a heading', '## ZQ2'],
  ['a table row', '| ZQ2 | a rule |'],
  ['prose', 'As ZQ2 says, a rule.'],
  ['an unclosed fence', '```\n- ZQ2 a rule.'],
  ['a fence inside a longer fence', '````\n```\n````\n- ZQ2 a rule.'],
  ['a closed fence', '```\n- ZQ2 a rule.\n```'],
]) {
  test(`RT5: a rule in ${form} is declared, so it needs a test`, () => {
    const text = `- ZQ1 a rule.\n${line}\n`;
    const at = text.split('\n').findIndex((l) => /\bZQ2\b/.test(l)) + 1;
    assert.deepEqual(check({ [RULES]: text, [TEST]: '// ZQ1' }), [untested('ZQ2', at)]);
    assert.deepEqual(check({ [RULES]: text, [TEST]: '// ZQ1 ZQ2' }), []);
  });
}

test('RT5: capitals-and-digits words of no rules file in prose are not rules of this one', () => {
  assert.deepEqual(check({ [RULES]: '- ZQ1 uses SHA256 and UTF8, see ADR-0006.\n', [TEST]: '// ZQ1' }), []);
});

test('RT18: a rules file in which no word is a rule fails', () => {
  assert.deepEqual(check({ [RULES]: '# ZQ\n\nOnly prose.\n', [TEST]: '// nothing' }), [`${RULES}: declares no rules`]);
});

test('RT5: a rule item with another code, or more than 3 digits, fails', () => {
  assert.deepEqual(check({ [RULES]: rules('ZQ1', 'ZX2'), [TEST]: '// ZQ1 ZX2' }), [`${RULES}:4: ZX2 does not start with this file's code ZQ`]);
  assert.deepEqual(check({ [RULES]: rules('ZQ1234'), [TEST]: '// ZQ1234' }), [`${RULES}:3: ZQ1234 is not ZQ followed by 1 to 3 digits`]);
});

test('RT6: an ID starting two rule items, or a CODE used by two files, fails; mentions elsewhere are fine', () => {
  assert.deepEqual(check({ [RULES]: rules('ZQ1', 'ZQ1'), [TEST]: '// ZQ1' }), [`${RULES}:4: ZQ1 is declared twice`]);
  assert.deepEqual(check({ [RULES]: '- ZQ1 a rule.\n- ZQ2 unlike ZQ1, another.\n', [TEST]: '// ZQ1 ZQ2' }), []);
  assert.deepEqual(check({ [RULES]: rules('ZQ1'), 'docs/rules/ZQ-other.md': rules('ZQ2'), [TEST]: '// ZQ1 ZQ2' }),
    ['docs/rules/ZQ-other.md: the code ZQ is already used by docs/rules/ZQ-flow.md']);
});

test('RT17: outside these tests, a code starting with Z is refused', () => {
  inRepo({ [RULES]: rules('ZQ1'), [TEST]: '// ZQ1' }, (root) => {
    assert.deepEqual(checkRuleTests(root), [`${RULES}: the code ZQ is reserved for the check's own tests`]);
  });
});

test('RT7: no rules files at all is a pass', () => {
  assert.deepEqual(check({ [TEST]: '// nothing' }), []);
});

test('RT7, RT8: run in a folder with no argument, it exits 1 listing every problem; 0 when all is well', () => {
  inRepo({ [`docs/rules/${AB}-flow.md`]: `- ${AB}1 x\n- ${AB}2 y\n- ${AB}3 z\n`, [TEST]: `// ${AB}2` }, (root) => {
    const run = spawnSync(process.execPath, [SCRIPT], { cwd: root, encoding: 'utf8' });
    assert.equal(run.status, 1);
    assert.equal(run.stderr.trim().split('\n').filter((l) => /has no test/.test(l)).length, 2);
    writeFileSync(path.join(root, TEST), `// ${AB}1 ${AB}2 ${AB}3`);
    assert.equal(spawnSync(process.execPath, [SCRIPT], { cwd: root, encoding: 'utf8' }).status, 0);
  });
});

test('RT7: scripts/test.sh runs it as its own unconditional line, under set -e, before it can exit', () => {
  const lines = readFileSync(path.join(ROOT, 'scripts', 'test.sh'), 'utf8').split('\n');
  const at = lines.indexOf('node .github/scripts/check-rule-tests.mjs');
  assert.ok(at > 0, 'the exact line, with nothing before or after it');
  assert.ok(lines.slice(0, at).some((l) => /^set -eu?$/.test(l)), 'set -e before it');
  const before = lines.slice(lines.findIndex((l) => l.startsWith('root=')), at);
  assert.ok(!before.some((l) => /^\s*exit\b/.test(l)), 'no exit before it in the main run');
  assert.ok(!before.some((l) => /^\s*(if|case|while|for)\b/.test(l)) || before.filter((l) => /^\s*(if|case|while|for)\b/.test(l)).length === before.filter((l) => /^\s*(fi|esac|done)\b/.test(l)).length, 'not inside a branch or loop');
});

test('RT9: docs/rules/README.md describes the way of working, in order', () => {
  const text = readFileSync(path.join(ROOT, 'docs', 'rules', 'README.md'), 'utf8').replace(/\s+/g, ' ');
  assert.match(text, /rules first[^.]*shown to Simon.*tests.*\/code-review medium.*before any production code.*then the code/i);
});

test('RT19: the command line checks even when reached through a link or another letter case', () => {
  inRepo({ [`docs/rules/${AB}-flow.md`]: `- ${AB}1 x\n`, [TEST]: '// nothing' }, (root) => {
    const link = path.join(root, 'linked-check.mjs');
    symlinkSync(SCRIPT, link);
    assert.equal(spawnSync(process.execPath, [link], { cwd: root, encoding: 'utf8' }).status, 1);
    const otherCase = SCRIPT.replace('/.github/', '/.GITHUB/');
    if (spawnSync('test', ['-f', otherCase]).status === 0) { // Only on a case-insensitive disk, as Macs have by default.
      assert.equal(spawnSync(process.execPath, [otherCase], { cwd: root, encoding: 'utf8' }).status, 1);
    }
  });
});

test('RT19: the command-line file holds no condition: it imports the check and runs it', () => {
  const text = readFileSync(SCRIPT, 'utf8');
  assert.match(text, /from '\.\/check-rule-tests-core\.mjs'/);
  assert.doesNotMatch(text, /\bif\s*\(\s*process\.argv/);
  assert.doesNotMatch(text, /import\.meta\.url/);
});

/** Every path under root with its size and modification time. */
const tree = (root) => readdirSync(root, { recursive: true }).sort().map((p) => { const s = statSync(path.join(root, p)); return `${p} ${s.size} ${s.mtimeMs}` });

test('RT10, RT15: it writes nothing, and two runs at once give the same answer', async () => {
  await inRepo({ [`docs/rules/${AB}-flow.md`]: `- ${AB}1 x\n- ${AB}2 y\n`, [TEST]: `// ${AB}1` }, async (root) => {
    const before = tree(root);
    const run = () => new Promise((done) => {
      const child = spawn(process.execPath, [SCRIPT], { cwd: root });
      let err = ''
      child.stderr.on('data', (d) => { err += d });
      child.on('close', (code) => done({ code, err }));
    });
    const [a, b] = await Promise.all([run(), run()]);
    assert.deepEqual(a, b);
    assert.equal(a.code, 1);
    assert.deepEqual(tree(root), before);
  });
});

test('RT11: names with spaces, dots and a leading dash are read as names', () => {
  assert.deepEqual(check({ 'docs/rules/ZQ-a b.c.md': rules('ZQ1'), 'frontend/__tests__/-x y.test.tsx': '// ZQ1' }), []);
});

test('RT11: a linked rules file or test file fails as a link and is not read', () => {
  inRepo({ [RULES]: rules('ZQ1'), 'outside.txt': '// ZQ1' }, (root) => {
    mkdirSync(path.join(root, 'frontend/__tests__'), { recursive: true });
    symlinkSync(path.join(root, 'outside.txt'), path.join(root, TEST));
    symlinkSync(path.join(root, RULES), path.join(root, 'docs/rules/ZX-link.md'));
    assert.deepEqual(checkRuleTests(root, FIXTURES), [
      untested('ZQ1'),
      'docs/rules/ZX-link.md: is a link; rules files must be real files',
      `${TEST}: is a link; test files must be real files`,
    ]);
  });
});

test('RT11: a linked folder, to outside the repository or to itself, is never entered', () => {
  const outside = repo({ '__tests__/a.test.ts': '// ZQ1' });
  try {
    inRepo({ [RULES]: rules('ZQ1') }, (root) => {
      mkdirSync(path.join(root, 'frontend'), { recursive: true });
      symlinkSync(path.join(outside, '__tests__'), path.join(root, 'frontend/__tests__'));
      symlinkSync(root, path.join(root, 'frontend/loop'));
      assert.deepEqual(checkRuleTests(root, FIXTURES), [
        untested('ZQ1'),
        'frontend/__tests__: is a link; folders are not followed',
        'frontend/loop: is a link; folders are not followed',
      ]);
    });
    inRepo({ [TEST]: '// ZQ1' }, (root) => {
      mkdirSync(path.join(root, 'docs'), { recursive: true });
      symlinkSync(path.join(outside, '__tests__'), path.join(root, 'docs/rules'));
      assert.deepEqual(checkRuleTests(root, FIXTURES), ['docs/rules: is a link; folders are not followed']);
    });
  } finally { rmSync(outside, { recursive: true, force: true }); }
});

test('RT12: a rules file or test file over 1 MiB fails with its name instead of being read', () => {
  const mib = 'x'.repeat(1024 * 1024);
  assert.deepEqual(check({ [RULES]: rules('ZQ1') + mib, [TEST]: '// ZQ1' }), [`${RULES}: is over 1 MiB`]);
  assert.deepEqual(check({ [RULES]: rules('ZQ1'), [TEST]: '// ZQ1\n' + mib }), [untested('ZQ1'), `${TEST}: is over 1 MiB`]);
});

test('RT14: a file or folder that cannot be read fails with its name; the check never passes on an error', { skip: process.getuid?.() === 0 }, () => {
  inRepo({ [RULES]: rules('ZQ1'), [TEST]: '// ZQ1', 'backend/A.Tests/b.test.cs': '// x' }, (root) => {
    const locked = [path.join(root, RULES), path.join(root, 'backend/A.Tests')];
    try {
      for (const p of locked) spawnSync('chmod', ['000', p]);
      assert.deepEqual(checkRuleTests(root, FIXTURES), ['backend/A.Tests: could not be read', `${RULES}: could not be read`]);
    } finally {
      for (const p of locked) spawnSync('chmod', ['700', p]);
    }
  });
});

test('this repository passes its own check', () => {
  assert.deepEqual(checkRuleTests(ROOT), []);
});
