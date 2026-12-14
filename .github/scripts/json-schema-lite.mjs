// A small JSON Schema (draft 2020-12) checker for the Plan file contracts (SWB-085). It supports only
// the keywords those schemas use, and throws on any other, so a schema can never rely on a rule that
// is silently skipped. validate(schema, value) returns a list of "path: problem" strings.
const NOTES = new Set(['$schema', '$id', 'title', 'description', '$comment', '$defs']);
const RULES = new Set(['type', 'enum', 'const', 'pattern', 'minLength', 'maxLength', 'minimum', 'maximum', 'format',
  'required', 'properties', 'additionalProperties', 'items', 'minItems', 'maxItems', 'uniqueItems', '$ref', 'oneOf']);
const DATE_TIME = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(\.\d+)?(Z|[+-](\d{2}):(\d{2}))$/;

/** An RFC 3339 date-time whose date exists and whose time and offset are in range (a leap second is :60). */
function isDateTime(text) {
  const m = DATE_TIME.exec(text);
  if (!m) return false;
  const [year, month, day, hour, minute, second] = m.slice(1, 7).map(Number);
  const days = new Date(Date.UTC(year, month, 0)).getUTCDate();
  const offsetOk = m[8] === 'Z' || (Number(m[9]) <= 23 && Number(m[10]) <= 59);
  return month >= 1 && month <= 12 && day >= 1 && day <= days && hour <= 23 && minute <= 59 && second <= 60 && offsetOk;
}

/** Throws on any keyword, format or reference the checker does not support, anywhere in the schema. */
function checkSchema(schema, root) {
  for (const key of Object.keys(schema)) if (!NOTES.has(key) && !RULES.has(key)) throw new Error(`unsupported keyword "${key}"`);
  if (schema.format !== undefined && schema.format !== 'date-time') throw new Error(`unsupported format "${schema.format}"`);
  if (schema.$ref !== undefined && !resolve(schema.$ref, root)) throw new Error(`unsupported $ref "${schema.$ref}"`);
  const nested = [...Object.values(schema.properties ?? {}), ...Object.values(schema.$defs ?? {}), ...(schema.oneOf ?? [])];
  if (schema.items) nested.push(schema.items);
  if (typeOf(schema.additionalProperties) === 'object') nested.push(schema.additionalProperties);
  for (const child of nested) checkSchema(child, root);
}

function resolve(ref, root) {
  const match = /^#\/\$defs\/([A-Za-z0-9_-]+)$/.exec(ref);
  return match ? root.$defs?.[match[1]] : undefined;
}

const typeOf = (value) => (value === null ? 'null' : Array.isArray(value) ? 'array' : typeof value);
const isType = (value, type) => (type === 'integer' ? Number.isInteger(value) : type === 'number' ? typeof value === 'number' : typeOf(value) === type);

export function validate(schema, value) {
  checkSchema(schema, schema);
  return check(schema, value, schema, '');
}

function check(schema, value, root, path) {
  const errors = [];
  const fail = (at, problem) => errors.push(`${at || '/'}: ${problem}`);
  if (schema.$ref !== undefined) errors.push(...check(resolve(schema.$ref, root), value, root, path));
  if (schema.oneOf) {
    const matches = schema.oneOf.filter((option) => check(option, value, root, path).length === 0).length;
    if (matches !== 1) fail(path, `must match exactly one of ${schema.oneOf.length} shapes (matches ${matches})`);
  }
  if (schema.type !== undefined) {
    const types = [].concat(schema.type);
    if (!types.some((type) => isType(value, type))) return [...errors, `${path || '/'}: must be ${types.join(' or ')}`];
  }
  if (schema.enum && !schema.enum.some((option) => option === value)) fail(path, `must be one of ${schema.enum.join(', ')}`);
  if (schema.const !== undefined && value !== schema.const) fail(path, `must be ${JSON.stringify(schema.const)}`);
  if (typeof value === 'string') {
    if (schema.pattern && !new RegExp(schema.pattern, 'u').test(value)) fail(path, `must match ${schema.pattern}`);
    if (schema.minLength !== undefined && [...value].length < schema.minLength) fail(path, `is shorter than ${schema.minLength}`);
    if (schema.maxLength !== undefined && [...value].length > schema.maxLength) fail(path, `is longer than ${schema.maxLength}`);
    if (schema.format === 'date-time' && !isDateTime(value)) fail(path, 'must be a date-time');
  }
  if (typeof value === 'number') {
    if (schema.minimum !== undefined && value < schema.minimum) fail(path, `is less than ${schema.minimum}`);
    if (schema.maximum !== undefined && value > schema.maximum) fail(path, `is more than ${schema.maximum}`);
  }
  if (typeOf(value) === 'object') {
    for (const key of schema.required ?? []) if (!(key in value)) fail(`${path}/${key}`, 'is required');
    for (const [key, item] of Object.entries(value)) {
      const known = schema.properties?.[key];
      if (known) errors.push(...check(known, item, root, `${path}/${key}`));
      else if (schema.additionalProperties === false) fail(`${path}/${key}`, 'is not allowed');
      else if (typeOf(schema.additionalProperties) === 'object') errors.push(...check(schema.additionalProperties, item, root, `${path}/${key}`));
    }
  }
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems) fail(path, `has fewer than ${schema.minItems} items`);
    if (schema.maxItems !== undefined && value.length > schema.maxItems) fail(path, `has more than ${schema.maxItems} items`);
    if (schema.uniqueItems && new Set(value.map((item) => JSON.stringify(item))).size !== value.length) fail(path, 'items are not unique');
    if (schema.items) value.forEach((item, index) => errors.push(...check(schema.items, item, root, `${path}/${index}`)));
  }
  return errors;
}
