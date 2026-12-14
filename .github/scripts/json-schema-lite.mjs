// A small JSON Schema (draft 2020-12) checker for the Plan file contracts (SWB-085). It supports only
// the keywords those schemas use, and throws on any other, so a schema can never rely on a rule that
// is silently skipped. validate(schema, value) returns a list of "path: problem" strings.
const NOTES = new Set(['$schema', '$id', 'title', 'description', '$comment', '$defs']);
const RULES = new Set(['type', 'enum', 'const', 'pattern', 'minLength', 'maxLength', 'minimum', 'maximum', 'format',
  'required', 'properties', 'additionalProperties', 'items', 'minItems', 'maxItems', 'uniqueItems', '$ref', 'oneOf']);
const DATE_TIME = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/;

const typeOf = (value) => (value === null ? 'null' : Array.isArray(value) ? 'array' : typeof value);
const isType = (value, type) => (type === 'integer' ? Number.isInteger(value) : type === 'number' ? typeof value === 'number' : typeOf(value) === type);

export function validate(schema, value, root = schema, path = '') {
  const errors = [];
  const fail = (at, problem) => errors.push(`${at || '/'}: ${problem}`);
  for (const key of Object.keys(schema)) if (!NOTES.has(key) && !RULES.has(key)) throw new Error(`unsupported keyword "${key}"`);
  if (schema.$ref !== undefined) {
    const match = /^#\/\$defs\/([A-Za-z0-9_-]+)$/.exec(schema.$ref);
    if (!match || !root.$defs?.[match[1]]) throw new Error(`unsupported $ref "${schema.$ref}"`);
    errors.push(...validate(root.$defs[match[1]], value, root, path));
  }
  if (schema.oneOf) {
    const matches = schema.oneOf.filter((option) => validate(option, value, root, path).length === 0).length;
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
    if (schema.format !== undefined) {
      if (schema.format !== 'date-time') throw new Error(`unsupported format "${schema.format}"`);
      if (!DATE_TIME.test(value)) fail(path, 'must be a date-time');
    }
  }
  if (typeof value === 'number') {
    if (schema.minimum !== undefined && value < schema.minimum) fail(path, `is less than ${schema.minimum}`);
    if (schema.maximum !== undefined && value > schema.maximum) fail(path, `is more than ${schema.maximum}`);
  }
  if (typeOf(value) === 'object') {
    for (const key of schema.required ?? []) if (!(key in value)) fail(`${path}/${key}`, 'is required');
    for (const [key, item] of Object.entries(value)) {
      const known = schema.properties?.[key];
      if (known) errors.push(...validate(known, item, root, `${path}/${key}`));
      else if (schema.additionalProperties === false) fail(`${path}/${key}`, 'is not allowed');
      else if (typeOf(schema.additionalProperties) === 'object') errors.push(...validate(schema.additionalProperties, item, root, `${path}/${key}`));
    }
  }
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems) fail(path, `has fewer than ${schema.minItems} items`);
    if (schema.maxItems !== undefined && value.length > schema.maxItems) fail(path, `has more than ${schema.maxItems} items`);
    if (schema.uniqueItems && new Set(value.map((item) => JSON.stringify(item))).size !== value.length) fail(path, 'items are not unique');
    if (schema.items) value.forEach((item, index) => errors.push(...validate(schema.items, item, root, `${path}/${index}`)));
  }
  return errors;
}
