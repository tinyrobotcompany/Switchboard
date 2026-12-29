// TT1 (docs/rules/TT-timing-tests.md): a backend test that asserts a wall-clock limit carries the Performance trait,
// so the hook skips it and CI runs it; no other test carries that trait.
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

export const PERFORMANCE_TRAIT = '[Trait("Category", "Performance")]';

const METHOD = /^\s*public\s+(?:async\s+)?(?:Task|void)\s+(\w+)\s*\(/;
const CLASS = /^\s*public\s+(?:sealed\s+)?(?:partial\s+)?class\s+\w+/;
const TEST_ATTRIBUTE = /^\s*\[(?:Fact|Theory)\b/;

/** True when a line asserts that a measured time is under a limit. */
export function assertsWallClock(line) {
  return /\bAssert\.True\s*\(/.test(line) && /(\bElapsed\b|\bp95\b)[^,]*</.test(line);
}

/** The attribute and comment lines directly above line `index`. */
function attributesAbove(lines, index) {
  const above = [];
  for (let i = index - 1; i >= 0 && /^\s*(\[|\/\/)/.test(lines[i]); i--) above.push(lines[i]);
  return above;
}

/** Every [Fact]/[Theory] method in one C# file: { name, performance, timing }. */
export function testsIn(source) {
  const lines = source.split('\n');
  let classPerformance = false;
  const tests = [];
  let current = null;
  lines.forEach((line, index) => {
    if (CLASS.test(line)) {
      classPerformance = attributesAbove(lines, index).some((a) => a.includes(PERFORMANCE_TRAIT));
      current = null;
      return;
    }
    const method = METHOD.exec(line);
    if (method) {
      const attributes = attributesAbove(lines, index);
      current = attributes.some((a) => TEST_ATTRIBUTE.test(a))
        ? {
            name: method[1],
            performance: classPerformance || attributes.some((a) => a.includes(PERFORMANCE_TRAIT)),
            timing: false,
          }
        : null;
      if (current) tests.push(current);
    }
    if (current && assertsWallClock(line)) current.timing = true;
  });
  return tests;
}

/** Sentences for every test that breaks TT1 in these files: { 'path': source }. */
export function timingProblems(files) {
  const problems = [];
  for (const [file, source] of Object.entries(files)) {
    for (const test of testsIn(source)) {
      if (test.timing && !test.performance) {
        problems.push(`${file}: ${test.name} asserts a wall-clock limit but has no ${PERFORMANCE_TRAIT}.`);
      }
      if (!test.timing && test.performance) {
        problems.push(`${file}: ${test.name} is marked Performance but asserts no wall-clock limit, so the hook would skip it.`);
      }
    }
  }
  return problems;
}

/** Every C# file under backend/<name>.Tests/, outside bin/ and obj/. */
export function backendTestFiles(root) {
  const files = {};
  const backend = path.join(root, 'backend');
  for (const project of readdirSync(backend, { withFileTypes: true })) {
    if (!project.isDirectory() || !project.name.endsWith('.Tests')) continue;
    const walk = (dir) => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) {
          if (entry.name !== 'bin' && entry.name !== 'obj') walk(full);
        } else if (entry.name.endsWith('.cs')) {
          files[path.relative(root, full)] = readFileSync(full, 'utf8');
        }
      }
    };
    walk(path.join(backend, project.name));
  }
  return files;
}
