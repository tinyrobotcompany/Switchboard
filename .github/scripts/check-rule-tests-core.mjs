// Every rule has a test (docs/rules/RT-rule-tests.md, Simon 2026-12-17). Each rule in docs/rules/<CODE>-<topic>.md must
// be named, as a whole word, by at least one test file; scripts/test.sh runs this, so the pre-commit hook and CI refuse
// a commit with a rule that has no test. It only reads, and never follows a link. The command line is
// check-rule-tests.mjs.
import { lstatSync, readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';

const RULES_FOLDER = 'docs/rules';
const LIMIT = 1024 * 1024; // RT12
// RT16: never read, at any depth: snapshots, fixtures, packages and build output.
const SKIPPED = new Set(['.git', '.artifacts', '.worktrees', 'node_modules', 'bin', 'obj', '.next', 'out', 'TestResults']);
const SOURCE = /\.(cs|ts|tsx|js|mjs|sh)$/; // RT2
const FILE_NAME = /^([A-Z]{2,4})-(.+)\.md$/; // RT4
// RT5, RT6: a line starting "- <letters><digits> " is a rule item; its letters must be the file's code.
const RULE_ITEM = /^- ([A-Z]{2,4})([0-9]+)(?= |$)/;

/** RT2: a source file under __tests__/ or a *.Tests/ folder, or named *.test.<source extension>. */
function isTestFile(relative) {
  if (!SOURCE.test(relative)) return false;
  const parts = relative.split('/');
  const folders = parts.slice(0, -1);
  return folders.includes('__tests__') || folders.some((f) => f.endsWith('.Tests')) || /\.test\.[a-z]+$/.test(parts.at(-1));
}

/** Every file under root, as repository-relative paths with '/', with the problems met on the way (RT11, RT14, RT16). */
function walk(root) {
  const files = [];
  const problems = [];
  const visit = (relative) => {
    let entries;
    try {
      entries = readdirSync(path.join(root, relative), { withFileTypes: true });
    } catch {
      problems.push(`${relative}: could not be read`);
      return;
    }
    for (const entry of entries) {
      const child = relative ? `${relative}/${entry.name}` : entry.name;
      // RT16: nothing is skipped inside docs/rules/.
      const rules = child === RULES_FOLDER || child.startsWith(`${RULES_FOLDER}/`);
      if (SKIPPED.has(entry.name) && !rules) continue;
      if (entry.isSymbolicLink()) {
        files.push({ path: child, link: true });
        continue;
      }
      if (entry.isDirectory()) visit(child);
      else if (entry.isFile()) files.push({ path: child, link: false });
      else if (rules) problems.push(`${child}: is not a file`);
    }
  };
  visit('');
  return { files, problems };
}

/** The text of a file, or why it cannot be had (RT12, RT14). */
function read(root, relative) {
  try {
    if (lstatSync(path.join(root, relative)).size > LIMIT) return { problem: `${relative}: is over 1 MiB` };
    return { text: readFileSync(path.join(root, relative), 'utf8') };
  } catch {
    return { problem: `${relative}: could not be read` };
  }
}

/**
 * The problems of the folder `root`, sorted; none means every rule has a test. `fixtures` allows codes starting with Z,
 * which only the check's own tests may use (RT17).
 */
export function checkRuleTests(root, { fixtures = false } = {}) {
  const { files, problems } = walk(root);
  // What a link points at, from its metadata only: it is never entered or read (RT11).
  const linkedFolder = (file) => {
    try {
      return statSync(path.join(root, file.path)).isDirectory();
    } catch {
      return false;
    }
  };

  const tests = [];
  const rulesFiles = [];
  for (const file of files) {
    // RT4: every file under docs/rules/, at any depth, is a rules file, README.md, or refused.
    const inRules = file.path.startsWith(`${RULES_FOLDER}/`);
    if (file.link) {
      if (linkedFolder(file)) problems.push(`${file.path}: is a link; folders are not followed`);
      else if (inRules) problems.push(`${file.path}: is a link; rules files must be real files`);
      else if (isTestFile(file.path)) problems.push(`${file.path}: is a link; test files must be real files`);
      continue;
    }
    if (inRules) rulesFiles.push(file.path);
    else if (isTestFile(file.path)) {
      const { text, problem } = read(root, file.path);
      if (problem) problems.push(problem);
      else tests.push(text);
    }
  }

  const owners = new Map(); // CODE -> the rules file that has it (RT6)
  const declared = []; // { file, line, id }
  for (const file of rulesFiles.sort()) {
    const name = path.posix.basename(file);
    const topLevel = path.posix.dirname(file) === RULES_FOLDER;
    if (topLevel && name === 'README.md') continue; // Declares nothing (RT4).
    const match = topLevel ? FILE_NAME.exec(name) : null;
    if (!match) {
      problems.push(`${file}: the name is not <CODE>-<topic>.md`);
      continue;
    }
    const code = match[1];
    if (code.startsWith('Z') && !fixtures) {
      problems.push(`${file}: the code ${code} is reserved for the check's own tests`);
      continue;
    }
    if (owners.has(code)) {
      problems.push(`${file}: the code ${code} is already used by ${owners.get(code)}`);
      continue;
    }
    owners.set(code, file);
    const { text, problem } = read(root, file);
    if (problem) {
      problems.push(problem);
      continue;
    }
    // RT5: every whole word of the file's code and digits is a rule, wherever it stands; no Markdown is parsed.
    const word = new RegExp(`(?<![A-Za-z0-9_])${code}([0-9]+)(?![A-Za-z0-9_])`, 'g');
    const first = new Map(); // ID -> where it first appears
    const items = new Set(); // IDs that start a "- <ID> " line (RT6)
    const malformed = new Set();
    const before = problems.length;
    text.split(/\r?\n/).forEach((line, index) => {
      const at = `${file}:${index + 1}`;
      const item = RULE_ITEM.exec(line);
      if (item && item[1] !== code) problems.push(`${at}: ${item[1]}${item[2]} does not start with this file's code ${code}`);
      else if (item && item[2].length <= 3) {
        const id = `${code}${item[2]}`;
        if (items.has(id)) problems.push(`${at}: ${id} is declared twice`);
        items.add(id);
      }
      for (const [id, digits] of line.matchAll(word)) {
        if (digits.length > 3) {
          if (!malformed.has(id)) problems.push(`${at}: ${id} is not ${code} followed by 1 to 3 digits`);
          malformed.add(id);
        } else if (!first.has(id)) first.set(id, at);
      }
    });
    for (const [id, at] of first) declared.push({ at, id });
    if (first.size === 0 && problems.length === before) problems.push(`${file}: declares no rules`); // RT18
  }

  for (const { at, id } of declared) {
    const word = new RegExp(`(?<![A-Za-z0-9_])${id}(?![A-Za-z0-9_])`); // RT3, RT13
    if (!tests.some((text) => word.test(text))) problems.push(`${at}: ${id} has no test that names it`);
  }
  return problems.sort((a, b) => a.localeCompare(b, 'en', { numeric: true }));
}

