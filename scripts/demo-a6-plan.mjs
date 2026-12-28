#!/usr/bin/env node
// BA27 (docs/rules/BA-batch-approval.md): writes a demo plan waiting at A6, and a demo copy of workflow standard 4,
// into Switchboard's state folder, so Simon can try the A6 picker before plan mode publishes the real standard 4.
//
//   node scripts/demo-a6-plan.mjs [--state <folder>] --repository owner/name --folder <clone of that repository>
//
// --state defaults to ~/.switchboard. The workflow copy is version 999, so it never takes the place of a real one;
// it refuses a standard-999 copy it did not write and an a6-demo plan already there, writes nothing else and runs
// nothing.
import { existsSync, mkdirSync, readFileSync, realpathSync, statSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const usage = 'Usage: node scripts/demo-a6-plan.mjs [--state <folder>] --repository owner/name --folder <clone>';
const demoVersion = 999;
const repositoryName = /^[A-Za-z0-9][A-Za-z0-9-]{0,38}\/[A-Za-z0-9_.][A-Za-z0-9_.-]{0,99}$/; // FB19
const fixtures = fileURLToPath(new URL('../test/fixtures/plan/', import.meta.url));
const id = 'a6-demo';

function fail(message) {
  process.stderr.write(`${message}\n`);
  process.exit(1);
}

function options(args) {
  const found = {};
  for (let i = 0; i < args.length; i += 2) {
    const [flag, value] = [args[i], args[i + 1]];
    if (!['--state', '--repository', '--folder'].includes(flag) || value === undefined) fail(usage);
    found[flag.slice(2)] = value;
  }
  if (!found.repository || !found.folder) fail(usage);
  found.state ??= path.join(homedir(), '.switchboard');
  return found;
}

/** The real path of a folder, or of its nearest parent that exists, so a link never hides the default folder. */
function real(folder) {
  const resolved = path.resolve(folder);
  if (existsSync(resolved)) return realpathSync(resolved);
  return path.join(real(path.dirname(resolved)), path.basename(resolved));
}

/** The demo copy: standard 4 as the fixture has it, as version 999, with S11 saying it is a demo. */
function demoWorkflow() {
  const workflow = JSON.parse(readFileSync(path.join(fixtures, 'workflows/standard-4.json'), 'utf8'));
  workflow.version = demoVersion;
  const build = workflow.steps.find((step) => step.id === 'S11');
  build.does = `Demo copy for trying A6 in Switchboard, not plan mode's workflow. ${build.does}`;
  return `${JSON.stringify(workflow, null, 2)}\n`;
}

function demoPlan(repository, folder) {
  const plan = JSON.parse(readFileSync(path.join(fixtures, 'batch/coding-factory/plan.json'), 'utf8'));
  plan.id = id;
  plan.idea = 'Demo: try approving a batch of issues at A6';
  plan.repository = { path: folder, name: repository, isNew: false };
  plan.workflow = { name: 'standard', version: demoVersion };
  return `${JSON.stringify(plan, null, 2)}\n`;
}

const given = options(process.argv.slice(2));
if (!repositoryName.test(given.repository) || given.repository.split('/').some((part) => part === '.' || part === '..')) {
  fail(`${given.repository} is not a repository name: use owner/name.`);
}
const folder = path.resolve(given.folder);
if (!existsSync(folder) || !statSync(folder).isDirectory()) fail(`${given.folder} is not a folder.`);
const state = real(given.state);

const plans = path.join(state, 'plans');
const copy = path.join(plans, '_workflows', `standard-${demoVersion}.json`);
const workflow = demoWorkflow();
if (existsSync(copy) && readFileSync(copy, 'utf8') !== workflow) {
  fail(`${copy}: standard-${demoVersion}.json is not the demo copy, so it is left as it is.`);
}
const planFolder = path.join(plans, id);
if (existsSync(planFolder)) fail(`${id} is already there: delete it in the Plan tab first.`);

// Everything is checked: now write.
mkdirSync(path.dirname(copy), { recursive: true, mode: 0o700 });
if (!existsSync(copy)) writeFileSync(copy, workflow, { flag: 'wx', mode: 0o600 });
mkdirSync(planFolder, { mode: 0o700 });
writeFileSync(path.join(planFolder, 'backlog.json'), readFileSync(path.join(fixtures, 'batch/coding-factory/backlog.json')), { flag: 'wx', mode: 0o600 });
writeFileSync(path.join(planFolder, 'plan.json'), demoPlan(given.repository, folder), { flag: 'wx', mode: 0o600 });
process.stdout.write(`Wrote the demo plan ${id} for ${given.repository}, waiting at A6, in ${plans}.\n`);
