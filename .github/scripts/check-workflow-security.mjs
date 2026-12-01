// Workflow hygiene gate: every third-party action is pinned to a full commit
// SHA, and every workflow declares explicit, non-broad top-level permissions.
// Usage: node check-workflow-security.mjs [.github/workflows]
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { normalized } from './action-version-only.mjs';

const USES = /^\s*(?:-\s+)?uses:\s*([^\s#]+)/;
const PINNED = /^[\w.-]+\/[\w.\/-]+@[0-9a-f]{40}$/;

/** Problems found in one workflow file; empty when it is clean. */
export function workflowProblems(name, text) {
  const problems = [];
  const lines = text.split('\n');
  lines.forEach((line, index) => {
    const match = USES.exec(line);
    if (!match) return;
    const reference = match[1].replace(/^["']|["']$/g, '');
    if (reference.startsWith('./')) return;
    if (!PINNED.test(reference)) problems.push(`${name}:${index + 1} action is not pinned to a full commit SHA: ${reference}`);
    // action-version-only.mjs recognises pin bumps only on "- uses:" lines.
    if (!/^\s*-\s+uses:/.test(line)) {
      problems.push(`${name}:${index + 1} put uses: on the first line of its step (- uses: ...) so action bumps are recognised`);
    }
  });
  const topLevel = lines.findIndex((line) => /^permissions:/.test(line));
  if (topLevel === -1) problems.push(`${name} declares no top-level permissions`);
  lines.forEach((line, index) => {
    const broad = /^(\s*)permissions:\s*(write-all|read-all)\s*$/.exec(line);
    if (!broad) return;
    const where = broad[1] ? `${name}:${index + 1}` : name;
    problems.push(`${where} uses broad permissions: ${broad[2]}`);
  });
  // A job allowed to write code-scanning results must run only pinned actions,
  // never repository code that a pull request could change.
  const jobs = text.split(/^jobs:\s*$/m)[1] ?? '';
  for (const [, job, body] of jobs.matchAll(/^ {2}([\w-]+):\n((?:(?: {4}.*)?\n)*)/gm)) {
    if (/^\s+security-events:\s*write\s*$/m.test(body) && /^\s+(?:-\s+)?run:/m.test(body)) {
      problems.push(`${name} job ${job} has security-events: write and runs repository code (run:); move run steps to a read-only job`);
    }
  }
  if (normalized(text) === null) {
    problems.push(`${name} cannot be parsed by action-version-only.mjs (unclosed quote?), so action bumps would need a changeset`);
  }
  return problems;
}

function main() {
  const directory = process.argv[2] ?? '.github/workflows';
  const files = readdirSync(directory).filter((file) => /\.ya?ml$/.test(file)).sort();
  if (files.length === 0) {
    console.error(`No workflows found in ${directory}.`);
    process.exit(1);
  }
  const problems = files.flatMap((file) => workflowProblems(file, readFileSync(path.join(directory, file), 'utf8')));
  if (problems.length > 0) {
    console.error(problems.join('\n'));
    process.exit(1);
  }
  console.log(`Workflow security: ${files.length} workflows checked, no problems.`);
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) main();
