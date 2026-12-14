// The small JSON Schema checker the Plan contracts are tested with (SWB-085).
import assert from 'node:assert/strict';
import test from 'node:test';
import { validate } from './json-schema-lite.mjs';

const ok = (schema, value) => assert.deepEqual(validate(schema, value), []);
const bad = (schema, value, message) => assert.ok(validate(schema, value).some((e) => e.includes(message)), `expected "${message}" in ${JSON.stringify(validate(schema, value))}`);

test('types, including integer and a list of types', () => {
  ok({ type: 'integer' }, 3);
  bad({ type: 'integer' }, 3.5, 'must be integer');
  ok({ type: ['string', 'null'] }, null);
  bad({ type: ['string', 'null'] }, 1, 'must be string or null');
  bad({ type: 'object' }, [], 'must be object');
  bad({ type: 'array' }, {}, 'must be array');
  ok({ type: 'boolean' }, false);
  ok({ type: 'number' }, 1.5);
});

test('enum, const, pattern and lengths', () => {
  ok({ enum: ['a', 'b'] }, 'a');
  bad({ enum: ['a', 'b'] }, 'c', 'must be one of a, b');
  bad({ const: true }, false, 'must be true');
  bad({ type: 'string', pattern: '^S[0-9]+$' }, 'X1', 'must match');
  bad({ type: 'string', minLength: 1 }, '', 'shorter than 1');
  bad({ type: 'string', maxLength: 3 }, 'abcd', 'longer than 3');
  ok({ type: 'string', maxLength: 3 }, 'abc');
  bad({ type: 'integer', minimum: 0 }, -1, 'less than 0');
  bad({ type: 'integer', maximum: 9 }, 10, 'more than 9');
});

test('a pattern applies only to strings, so a nullable pattern accepts null', () => {
  ok({ type: ['string', 'null'], pattern: '^A[0-9]$' }, null);
});

test('date-time strings', () => {
  ok({ type: 'string', format: 'date-time' }, '2026-12-14T10:42:00Z');
  ok({ type: 'string', format: 'date-time' }, '2026-12-14T10:42:00.123+01:00');
  bad({ type: 'string', format: 'date-time' }, '14 Dec 2026', 'must be a date-time');
});

test('objects: required, properties and no extra fields', () => {
  const schema = { type: 'object', additionalProperties: false, required: ['a'], properties: { a: { type: 'string' }, b: { type: 'integer' } } };
  ok(schema, { a: 'x' });
  bad(schema, {}, '/a: is required');
  bad(schema, { a: 'x', c: 1 }, '/c: is not allowed');
  bad(schema, { a: 1 }, '/a: must be string');
  ok({ type: 'object', additionalProperties: { type: 'integer' } }, { x: 1 });
  bad({ type: 'object', additionalProperties: { type: 'integer' } }, { x: 'no' }, '/x: must be integer');
});

test('arrays: items, minItems, maxItems and uniqueItems', () => {
  ok({ type: 'array', items: { type: 'integer' } }, [1, 2]);
  bad({ type: 'array', items: { type: 'integer' } }, [1, 'x'], '/1: must be integer');
  bad({ type: 'array', minItems: 1 }, [], 'fewer than 1 items');
  bad({ type: 'array', maxItems: 1 }, [1, 2], 'more than 1 items');
  bad({ type: 'array', uniqueItems: true }, [1, 1], 'items are not unique');
});

test('local $ref and oneOf', () => {
  const schema = { $defs: { n: { type: 'integer' } }, type: 'object', properties: { x: { $ref: '#/$defs/n' } } };
  ok(schema, { x: 1 });
  bad(schema, { x: 'a' }, '/x: must be integer');
  const either = { oneOf: [{ type: 'integer' }, { type: 'string' }] };
  ok(either, 'a');
  bad(either, true, 'must match exactly one');
  bad({ oneOf: [{ type: 'integer' }, { type: 'number' }] }, 1, 'must match exactly one');
});

test('an unsupported keyword or reference is a schema error, never silently ignored', () => {
  assert.throws(() => validate({ type: 'string', format: 'email' }, 'a'), /unsupported format/);
  assert.throws(() => validate({ if: {} }, 1), /unsupported keyword "if"/);
  assert.throws(() => validate({ $ref: 'other.json' }, 1), /unsupported \$ref/);
  ok({ $schema: 'x', $id: 'y', title: 't', description: 'd', $comment: 'c', type: 'null' }, null);
});

test('an unsupported keyword anywhere in the schema is an error, even where no value reaches it', () => {
  const optional = { type: 'object', properties: { a: { type: 'string' }, rare: { type: 'string', format: 'uri' } } };
  assert.throws(() => validate(optional, { a: 'x' }), /unsupported format "uri"/);
  assert.throws(() => validate({ $defs: { unused: { if: {} } }, type: 'null' }, null), /unsupported keyword "if"/);
  assert.throws(() => validate({ type: 'array', items: { not: {} } }, []), /unsupported keyword "not"/);
  assert.throws(() => validate({ type: 'object', additionalProperties: { $ref: 'x.json' } }, {}), /unsupported \$ref/);
  assert.throws(() => validate({ oneOf: [{ type: 'null' }, { contains: {} }] }, null), /unsupported keyword "contains"/);
});

test('a date-time must be a real moment: month, day, time and offset in range', () => {
  for (const good of ['2024-02-29T23:59:59Z', '2026-12-31T00:00:00-12:00', '2026-04-30T12:30:00+14:00']) ok({ type: 'string', format: 'date-time' }, good);
  for (const wrong of ['2026-99-99T99:99:99Z', '2026-13-01T00:00:00Z', '2026-00-10T00:00:00Z', '2026-04-31T00:00:00Z', '2025-02-29T00:00:00Z',
    '2026-12-14T24:00:00Z', '2026-12-14T10:60:00Z', '2026-12-14T10:00:61Z', '2026-12-14T10:00:00+99:99', '2026-12-14T10:00:00+05:60']) {
    bad({ type: 'string', format: 'date-time' }, wrong, 'must be a date-time');
  }
});
