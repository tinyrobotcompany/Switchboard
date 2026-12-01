// Plans a release for the validated main commit.
// Usage: node release-plan.mjs <validated-commit-sha>   (run inside the checkout)
// Prints JSON: {release:false, reason} or {release:true, tag, bump, tagExists, notes}.
// A retry after tagging but before publication yields the same tag and notes.
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

const BUMPS = ['major', 'minor', 'patch'];
const TITLES = { major: 'Major changes', minor: 'Minor changes', patch: 'Patch changes' };
const TAG = /^v(\d+)\.(\d+)\.(\d+)$/;

/** Bump and human-readable note from one changeset file's text. */
export function parseChangeset(text) {
  const match = /^---\s*\n([\s\S]*?)\n---\s*\n?([\s\S]*)$/.exec(text);
  if (!match) throw new Error('changeset has no front matter');
  const bump = /:\s*(\w+)\s*$/m.exec(match[1])?.[1];
  if (!BUMPS.includes(bump)) throw new Error(`changeset bump must be one of ${BUMPS.join(', ')}`);
  const note = match[2].trim();
  if (!note) throw new Error('changeset note is empty');
  return { bump, note };
}

/** Next semantic version after `current` (null when there is no release yet). */
export function nextVersion(current, bumps) {
  let [major, minor, patch] = current ? current.split('.').map(Number) : [0, 0, 0];
  if (bumps.includes('major')) return `${major + 1}.0.0`;
  if (bumps.includes('minor')) return `${major}.${minor + 1}.0`;
  return `${major}.${minor}.${patch + 1}`;
}

/** Markdown release notes grouped by bump, largest first. */
export function releaseNotes(changesets) {
  return BUMPS.map((bump) => {
    const notes = changesets.filter((c) => c.bump === bump);
    if (notes.length === 0) return null;
    const items = notes.map((c) => `- ${c.note.split('\n').join('\n  ')}`).join('\n');
    return `## ${TITLES[bump]}\n\n${items}\n`;
  }).filter(Boolean).join('\n');
}

function git(...args) {
  return execFileSync('git', args, { encoding: 'utf8' }).trim();
}

function versionTags(args) {
  return git('tag', '--list', 'v*', ...args).split('\n').filter((tag) => TAG.test(tag));
}

function compareTags(a, b) {
  const [x, y] = [TAG.exec(a).slice(1).map(Number), TAG.exec(b).slice(1).map(Number)];
  return x[0] - y[0] || x[1] - y[1] || x[2] - y[2];
}

function changesetsBetween(base, head) {
  const range = base ? [`${base}..${head}`] : [head];
  const files = git('log', '--diff-filter=A', '--name-only', '--format=', ...range, '--', '.changeset/*.md')
    .split('\n').filter((file) => file && file !== '.changeset/README.md');
  return [...new Set(files)].sort().map((file) => parseChangeset(git('show', `${head}:${file}`)));
}

export function plan(expectedSha) {
  const head = git('rev-parse', 'HEAD');
  if (head !== expectedSha) throw new Error(`checkout ${head} does not match the validated commit ${expectedSha}`);

  // Retry: this commit already carries a release tag, so republish that release.
  const ownTag = versionTags(['--points-at', head]).sort(compareTags).at(-1);
  const reachable = versionTags(['--merged', head]).filter((tag) => tag !== ownTag).sort(compareTags);
  const base = reachable.at(-1) ?? null;
  const changesets = changesetsBetween(base, head);
  if (!ownTag && changesets.length === 0) return { release: false, reason: 'no pending changesets' };

  const bumps = changesets.map((c) => c.bump);
  const tag = ownTag ?? `v${nextVersion(base?.slice(1) ?? null, bumps)}`;
  if (!ownTag && git('tag', '--list', tag) === tag) throw new Error(`tag ${tag} already exists on another commit`);
  const bump = BUMPS.find((b) => bumps.includes(b)) ?? 'patch';
  return { release: true, tag, bump, tagExists: Boolean(ownTag), notes: releaseNotes(changesets) };
}

function main() {
  try {
    console.log(JSON.stringify(plan(process.argv[2] ?? '')));
  } catch (error) {
    console.error(`Release plan failed: ${error.message}`);
    process.exit(1);
  }
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) main();
