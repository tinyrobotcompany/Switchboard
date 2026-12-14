// Every committed session fixture must be free of personal data (PRD §6, SWB-030).
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { unelidedAccountState, unzeroedIds } from './sanitise-fixtures.mjs';

const ROOT = fileURLToPath(new URL('../../test/fixtures/', import.meta.url));
const files = (function walk(dir) {
  return readdirSync(dir).flatMap((name) => {
    const full = path.join(dir, name);
    return statSync(full).isDirectory() ? walk(full) : [full];
  });
})(ROOT);
const relative = (file) => path.relative(ROOT, file);
const textFiles = files.filter((file) => /\.(jsonl|json|txt|md)$/.test(file));

const FORBIDDEN = [
  [/\/Users\/(?!example\b)[^/\s"]+/, 'a home directory other than /Users/example'],
  [/-Users-(?!example-|example\b)[A-Za-z0-9]+/, 'a Claude project folder derived from a real home directory'],
  [/simonholmes/i, 'the account handle'],
  [/923dd002-44bc-431c-b986-464d2ca524a2/, 'an Azure subscription id'],
];
const EMAIL = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
const ALLOWED_EMAILS = new Set(['demo@example.com', 'noreply@anthropic.com']);

test('session fixtures exist and are described in a README', () => {
  assert.ok(files.some((file) => file.endsWith('.jsonl')), 'no .jsonl fixtures found');
  assert.ok(files.some((file) => relative(file) === 'README.md'), 'test/fixtures/README.md is missing');
});

test('no fixture contains personal paths, handles or identifiers', () => {
  for (const file of textFiles) {
    const text = readFileSync(file, 'utf8');
    for (const [pattern, what] of FORBIDDEN) assert.doesNotMatch(text, pattern, `${relative(file)} contains ${what}`);
    for (const email of text.match(EMAIL) ?? []) assert.ok(ALLOWED_EMAILS.has(email), `${relative(file)} contains an e-mail address`);
  }
});

// Paths under the placeholder home must be generic, never the capture machine's folder layout.
const ALLOWED_EXAMPLE_PATHS = /^\/Users\/example(\/?$|\/(demo-project|capture|\.claude|\.codex)(\/|$))/;

test('placeholder-home paths use only generic fixture locations', () => {
  for (const file of textFiles) {
    for (const [found] of readFileSync(file, 'utf8').matchAll(/\/Users\/example[^\s"'\\;`…<>),]*/g)) {
      assert.match(found, ALLOWED_EXAMPLE_PATHS, `${relative(file)} contains a local folder layout: ${found}`);
    }
  }
});

test('identifiers are zeroed and account state is elided under every sensitive key', () => {
  // A .jsonl file holds one document per line; a .json file is one document, however it is laid out.
  for (const file of files.filter((f) => /\.jsonl?$/.test(f))) {
    const text = readFileSync(file, 'utf8').trimEnd();
    (file.endsWith('.jsonl') ? text.split('\n') : [text]).forEach((line, index) => {
      assert.deepEqual(unzeroedIds(JSON.parse(line)), [], `${relative(file)}:${index + 1} has unzeroed identifiers`);
      assert.deepEqual(unelidedAccountState(JSON.parse(line)), [], `${relative(file)}:${index + 1} has account plan, credit or rate-limit state`);
    });
  }
});

test('every JSON Lines fixture parses line by line', () => {
  for (const file of files.filter((f) => f.endsWith('.jsonl'))) {
    readFileSync(file, 'utf8').trimEnd().split('\n').forEach((line, index) => {
      assert.doesNotThrow(() => JSON.parse(line), `${relative(file)}:${index + 1}`);
    });
  }
});
