// Aggregate gate. Input: NEEDS_JSON, the JSON of the job's `needs` context.
// Passes only when every child job succeeded. Failed, cancelled and skipped
// children block, and so does unreadable input or an empty set of children.
import { pathToFileURL } from 'node:url';

/** Descriptions of the children that keep the gate closed; empty when it may pass. */
export function failedJobs(results) {
  const entries = Object.entries(results);
  if (entries.length === 0) return ['no child jobs were reported'];
  return entries
    .filter(([, job]) => job?.result !== 'success')
    .map(([name, job]) => `${name} (${job?.result ?? 'unknown'})`);
}

function main() {
  let results;
  try {
    results = JSON.parse(process.env.NEEDS_JSON ?? '');
  } catch {
    results = undefined;
  }
  if (results === null || typeof results !== 'object' || Array.isArray(results)) {
    console.error('NEEDS_JSON must be the JSON object of child job results.');
    process.exit(1);
  }
  const failures = failedJobs(results);
  if (failures.length > 0) {
    console.error(`Required child jobs did not succeed: ${failures.join(', ')}`);
    process.exit(1);
  }
  console.log('Every required child job succeeded.');
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) main();
