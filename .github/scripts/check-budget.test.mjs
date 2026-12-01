// Guards the visible check budget on pull requests (global AGENTS.md §6):
// unique check names, at most 8 on a typical PR, and no clash with the
// "CodeQL" check GitHub adds when results are uploaded to code scanning.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const DIRECTORY = fileURLToPath(new URL('../workflows/', import.meta.url));
const workflows = readdirSync(DIRECTORY)
  .filter((file) => /\.ya?ml$/.test(file))
  .map((file) => ({ file, text: readFileSync(path.join(DIRECTORY, file), 'utf8') }));

const runsOnPullRequests = ({ text }) => /^\s{2}pull_request(_target)?:/m.test(text);
// Job display names: "    name:" directly under a job id in the jobs map.
const jobNames = ({ text }) => [...text.split(/^jobs:\s*$/m)[1].matchAll(/^ {2}[\w-]+:\n(?: {4}#.*\n)* {4}name: (.+)$/gm)].map((m) => m[1].trim());
const uploadsCodeScanning = workflows.some(({ text }) => /codeql-action\/upload-sarif@/.test(text));

const visible = workflows.filter(runsOnPullRequests).flatMap(jobNames);
if (uploadsCodeScanning) visible.push('CodeQL');

test('every job that runs on pull requests has a display name', () => {
  for (const workflow of workflows.filter(runsOnPullRequests)) {
    const jobs = [...workflow.text.split(/^jobs:\s*$/m)[1].matchAll(/^ {2}[\w-]+:$/gm)].length;
    assert.equal(jobNames(workflow).length, jobs, `${workflow.file}: name every job`);
  }
});

test('check names on a pull request are unique', () => {
  assert.equal(new Set(visible).size, visible.length, `duplicates in: ${visible.join(', ')}`);
});

test('at most 8 checks are visible on a typical pull request', () => {
  assert.ok(visible.length <= 8, `${visible.length} checks: ${visible.join(', ')}`);
});

test('the five required checks are all produced on pull requests', () => {
  for (const name of ['Branch Name', 'PR Title (Conventional Commits)', 'CI Required', 'Security Audit Required', 'Codex Review'])
    assert.ok(visible.includes(name), `${name} is not produced`);
});

test('CodeQL results are uploaded to code scanning', () => {
  assert.ok(uploadsCodeScanning);
});
