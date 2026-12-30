// docs/rules/TT-timing-tests.md. TT1: a backend test that asserts a wall-clock limit carries the Performance trait, so
// the hook skips it and CI runs it, and no other test carries it. TT5: a wait in a test the hook runs, for something
// that does happen, allows at least 30 seconds. TT6: both read whole statements, member by member.
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

export const PERFORMANCE_TRAIT = '[Trait("Category", "Performance")]';
export const PATIENCE_SECONDS = 30;

// Any member declaration with a modifier: a test, a helper, a property. Each one ends the member before it (TT6).
const MEMBER = /^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|internal|protected|static|async|override|sealed|readonly)\s+)+[\w<>[\],.?() ]+?\s+(\w+)\s*(?:\(|=|\{|$)/;
const CLASS = /^\s*(?:(?:public|private|internal|protected|static|sealed|partial|abstract)\s+)*(?:class|record|struct)\s+\w+/;
const TEST_ATTRIBUTE = /^\s*\[(?:Fact|Theory)\b/;

/** True when a statement asserts something about a measured time (TT1, TT6). */
export function assertsWallClock(statement) {
  return /\bAssert\.(?:True|False|InRange)\s*\(/.test(statement) && /elapsed\w*|\bp\d\d\b/i.test(statement);
}

function seconds(unit, value) {
  const n = Number(value);
  return unit === 'Milliseconds' ? n / 1000 : unit === 'Minutes' ? n * 60 : n;
}

// The waits for something that does happen (TT5); each pattern captures the time it allows.
const WAITS = [
  ['WaitAsync', /\.WaitAsync\(\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['Wait', /\.Wait\(\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['CancellationTokenSource', /new\s+CancellationTokenSource\(\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['NextAsync', /NextAsync\(\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['WaitFor', /WaitFor\w*Async\([^;]*?TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['Patience', /\bPatience\s*=\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['default', /\?\?\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
  ['deadline', /while\s*\([^;]*Elapsed\w*\s*<\s*TimeSpan\.From(Seconds|Milliseconds|Minutes)\(\s*([\d.]+)\s*\)/],
];

/** The short waits in one statement: [{ kind, seconds }] (TT5). A check that nothing happens is not a wait. */
export function shortWaits(statement) {
  if (/StaysQuietAsync/.test(statement)) return [];
  return WAITS.flatMap(([kind, pattern]) => {
    const match = pattern.exec(statement);
    return match && seconds(match[1], match[2]) < PATIENCE_SECONDS ? [{ kind, seconds: seconds(match[1], match[2]) }] : [];
  });
}

/** The attribute and comment lines directly above line `index`. */
function attributesAbove(lines, index) {
  const above = [];
  for (let i = index - 1; i >= 0 && /^\s*(\[|\/\/)/.test(lines[i]); i--) above.push(lines[i]);
  return above;
}

/** Every member of one C# file: { name, test, performance, statements } (TT6). */
export function membersIn(source) {
  const lines = source.split('\n');
  const members = [];
  let classPerformance = false;
  let current = null;
  lines.forEach((line, index) => {
    if (CLASS.test(line)) {
      classPerformance = attributesAbove(lines, index).some((a) => a.includes(PERFORMANCE_TRAIT));
      current = null;
      return;
    }
    const member = MEMBER.exec(line);
    if (member) {
      const attributes = attributesAbove(lines, index);
      current = {
        name: member[1],
        test: attributes.some((a) => TEST_ATTRIBUTE.test(a)),
        performance: classPerformance || attributes.some((a) => a.includes(PERFORMANCE_TRAIT)),
        text: [],
      };
      members.push(current);
    }
    if (current) current.text.push(line.replace(/\/\/.*$/, ''));
  });
  return members.map(({ text, ...rest }) => ({
    ...rest,
    statements: text.join(' ').replace(/\s+/g, ' ').split(/;/),
  }));
}

/** Every [Fact]/[Theory] method in one C# file: { name, performance, timing }. */
export function testsIn(source) {
  return membersIn(source)
    .filter((m) => m.test)
    .map((m) => ({ name: m.name, performance: m.performance, timing: m.statements.some(assertsWallClock) }));
}

/** Sentences for every test that breaks TT1 or TT5 in these files: { 'path': source }. */
export function timingProblems(files) {
  const problems = [];
  for (const [file, source] of Object.entries(files)) {
    for (const member of membersIn(source)) {
      const timing = member.statements.some(assertsWallClock);
      if (member.test && timing && !member.performance) {
        problems.push(`${file}: ${member.name} asserts a wall-clock limit but has no ${PERFORMANCE_TRAIT}.`);
      }
      if (member.test && !timing && member.performance) {
        problems.push(`${file}: ${member.name} is marked Performance but asserts no wall-clock limit, so the hook would skip it.`);
      }
      if (member.performance) continue;
      for (const wait of member.statements.flatMap(shortWaits)) {
        problems.push(`${file}: ${member.name} waits ${wait.seconds} s (${wait.kind}); a wait for something that does happen allows at least ${PATIENCE_SECONDS} s.`);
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
