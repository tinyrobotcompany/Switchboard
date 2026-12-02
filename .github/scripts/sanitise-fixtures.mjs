// Turns captured Claude Code / Codex session logs into committable test fixtures.
// Usage: node sanitise-fixtures.mjs --home <dir> [--map <from>=<to>]... [--max <n>] [--shallow <types>] <in.jsonl> <out.jsonl>
// Rewrites home paths and project folder names, replaces e-mail addresses, zeroes
// account identifiers and elides very long strings (system prompts, tool lists).
import { readFileSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const ZERO_ID = '00000000-0000-0000-0000-000000000000';
export const ID_KEYS = new Set(['accountUuid', 'organizationUuid', 'account_uuid', 'organization_uuid', 'creator_account_id', 'creator_user_id']);
const EMAIL = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
// Subscription plan, credit balance and rate-limit state of the capturing account.
export const ACCOUNT_STATE_KEYS = new Set(['rate_limits', 'credits', 'balance', 'plan_type', 'quotaLimits']);

/** Keys under ACCOUNT_STATE_KEYS, at any depth, whose value is not elided. */
export function unelidedAccountState(value, key) {
  if (ACCOUNT_STATE_KEYS.has(key)) return value === '[elided]' ? [] : [key];
  if (Array.isArray(value)) return value.flatMap((item) => unelidedAccountState(item));
  if (value && typeof value === 'object') return Object.entries(value).flatMap(([k, v]) => unelidedAccountState(v, k));
  return [];
}

/** Keys under ID_KEYS, at any depth, whose value is not the zero id. */
export function unzeroedIds(value, key) {
  if (ID_KEYS.has(key) && value !== ZERO_ID) return [key];
  if (Array.isArray(value)) return value.flatMap((item) => unzeroedIds(item));
  if (value && typeof value === 'object') return Object.entries(value).flatMap(([k, v]) => unzeroedIds(v, k));
  return [];
}

// Claude Code names a project folder after its path with every other character as "-".
const slug = (path) => path.replace(/[^A-Za-z0-9]/g, '-');

function pairs({ home, replacements = [] }) {
  const all = [...replacements, [home, '/Users/example']];
  return all.flatMap(([from, to]) => [[from, to], [slug(from), slug(to)]]);
}

/** Applies path, project-folder and e-mail rewrites to one string. */
export function sanitiseText(text, options) {
  let out = text;
  for (const [from, to] of pairs(options)) out = out.split(from).join(to);
  return out.replace(EMAIL, 'demo@example.com');
}

function sanitiseValue(value, options, key) {
  if (ID_KEYS.has(key) && typeof value === 'string') return ZERO_ID;
  if (ACCOUNT_STATE_KEYS.has(key)) return '[elided]';
  if (typeof value === 'string') {
    const text = sanitiseText(value, options);
    return text.length > options.maxString ? `[elided ${text.length} characters]` : text;
  }
  if (Array.isArray(value)) return value.map((item) => sanitiseValue(item, options));
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, sanitiseValue(v, options, k)]));
  }
  return value;
}

function lineType(value) {
  return value?.payload?.type ? `${value.type}/${value.payload.type}` : value?.type;
}

// Line types Switchboard ignores keep only their top-level plain fields, so fixtures stay small.
function shallowCopy(value, options) {
  return Object.fromEntries(Object.entries(value).map(([key, v]) => {
    if (v === null || typeof v !== 'object') return [key, sanitiseValue(v, options, key)];
    if (key === 'payload' && typeof v.type === 'string') return [key, { type: v.type, elided: true }];
    return [key, '[elided]'];
  }));
}

/** Sanitises JSON Lines text; refuses unparseable lines; drops blank lines. */
export function sanitiseJsonl(text, options) {
  const settings = { maxString: 4000, shallow: [], ...options };
  return text.split('\n').map((line, index) => {
    if (!line.trim()) return null;
    let value;
    try {
      value = JSON.parse(line);
    } catch {
      throw new Error(`line ${index + 1} is not valid JSON`);
    }
    const shallow = settings.shallow.includes(lineType(value)) || settings.shallow.includes(value?.type);
    return JSON.stringify(shallow ? shallowCopy(value, settings) : sanitiseValue(value, settings));
  }).filter((line) => line !== null).join('\n') + '\n';
}

function main(argv) {
  const options = { replacements: [] };
  const files = [];
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--home') options.home = argv[++i];
    else if (argv[i] === '--map') options.replacements.push(argv[++i].split('='));
    else if (argv[i] === '--max') options.maxString = Number(argv[++i]);
    else if (argv[i] === '--shallow') options.shallow = argv[++i].split(',');
    else files.push(argv[i]);
  }
  if (!options.home || files.length !== 2) {
    console.error('usage: sanitise-fixtures.mjs --home <dir> [--map from=to]... [--max n] [--shallow t1,t2] <in> <out>');
    process.exit(2);
  }
  writeFileSync(files[1], sanitiseJsonl(readFileSync(files[0], 'utf8'), options));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) main(process.argv.slice(2));
