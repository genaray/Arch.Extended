/** Questions about entities that need no page: building requests, finding what changed, turning values into plain data. */

import { number } from './format.js';

/**
 * The query of the entity list before the user filters anything. with, any and without are lists of full component type names,
 * where is a list of { component, path, op, value }, skip and take page the result.
 */
export const DEFAULT_QUERY = { with: [], any: [], without: [], where: [], skip: 0, take: 100 };

/**
 * What the user is doing in the menu that adds a filter: the kind of filter, what they typed to find a component,
 * and for a filter on a value the component, the field, the comparison and the value chosen so far.
 *
 * @returns {{ open: boolean, kind: string, search: string, component: string|null, field: string|null, op: string, value: string }}
 *   A builder that has nothing chosen yet.
 */
export function emptyBuilder() {
  return { open: false, kind: 'with', search: '', component: null, field: null, op: '==', value: '' };
}

/** The comparisons that make sense for each kind of field the server reports. */
const OPERATORS = {
  Number: ['<', '<=', '==', '!=', '>=', '>'],
  Boolean: ['==', '!='],
  Enum: ['==', '!='],
  Text: ['==', '!=', 'contains']
};

/**
 * The comparisons for a kind of field, equality for anything unknown.
 *
 * @param {string} kind The kind of the field: 'Number', 'Boolean', 'Enum' or 'Text'.
 * @returns {string[]} The operators, the first one is the default.
 */
export function operatorsFor(kind) {
  return OPERATORS[kind] ?? OPERATORS.Boolean;
}

/**
 * A filter on a value in words a person reads: 'X > 500'.
 *
 * @param {{ path: string, op: string, value: string }} filter The filter.
 * @returns {string} The text, an empty value is written as two quotes.
 */
export function describeWhere(filter) {
  return `${filter.path} ${filter.op} ${filter.value === '' ? '""' : filter.value}`;
}

/**
 * The part of a type name after the last dot.
 *
 * @param {string} fullName The full type name.
 * @returns {string} The short name.
 */
export function shortName(fullName) {
  return fullName.split('.').at(-1);
}

/** How long a changed value stays marked, so the eye has time to find it. */
export const CHANGE_MARK_MS = 1600;

/**
 * The address that lists the entities of a query. Empty lists are left out.
 *
 * @param {object} query The query, see DEFAULT_QUERY.
 * @returns {string} The address on the server.
 */
export function entitiesUrl(query) {
  const parameters = new URLSearchParams();
  for (const mode of ['with', 'any', 'without']) {
    for (const name of query[mode]) {
      parameters.append(mode, name);
    }
  }

  for (const filter of query.where ?? []) {
    parameters.append('where', `${filter.component}|${filter.path}|${filter.op}|${filter.value}`);
  }

  parameters.set('skip', String(query.skip));
  parameters.set('take', String(query.take));
  return `/api/entities?${parameters}`;
}

/**
 * The address that inspects one entity. Id and version together identify it, ids are reused after an entity was destroyed.
 *
 * @param {number} id The id of the entity.
 * @param {number} version The version of the entity.
 * @returns {string} The address on the server.
 */
export function entityUrl(id, version) {
  return `/api/entities/${id}/${version}`;
}

/**
 * Two queries ask for the same entities if their key is the same.
 *
 * @param {object} query The query, see DEFAULT_QUERY.
 * @returns {string} The key.
 */
export function queryKey(query) {
  return JSON.stringify([query.with, query.any, query.without, query.where ?? [], query.skip, query.take]);
}

/**
 * The key of an entity, for comparing and for rows.
 *
 * @param {number} id The id of the entity.
 * @param {number} version The version of the entity.
 * @returns {string} The key.
 */
export function entityKey(id, version) {
  return `${id}:${version}`;
}

/** Walks a value and everything inside of it, parents before their parts. Gives [path, value], the path of a part is the path of its parent and its name. */
function* walkValue(value, path) {
  yield [path, value];
  for (const child of value.children ?? []) {
    yield* walkValue(child, `${path}/${child.name}`);
  }
}

/** Walks every part of every component of an entity. Gives [path, value], the path starts with the name of the component. */
function* walkDetails(details) {
  for (const component of details.components) {
    yield* walkValue(component.value, component.name);
  }
}

/**
 * All parts of an entity as path to text, for example 'Position/X' to '1.5'.
 *
 * @param {object} details The entity as the server describes it.
 * @returns {Map<string, string>} The text of every part by its path.
 */
export function flatten(details) {
  const parts = new Map();
  for (const [path, value] of walkDetails(details)) {
    parts.set(path, value.text);
  }

  return parts;
}

/** How many readings of a number are kept: two a second for a minute. */
export const HISTORY_POINTS = 120;

/**
 * The numbers of an entity: path to value. Paths are the same as in flatten, so a number can be found again after the entity was read anew.
 * Pointers, which are shown in hexadecimal, are not numbers to draw.
 *
 * @param {object} details The entity as the server describes it.
 * @returns {Map<string, number>} The numbers by their path.
 */
export function numericValues(details) {
  const numbers = new Map();
  for (const [path, value] of walkDetails(details)) {
    const parsed = Number(value.text);
    if (value.kind === 'Number' && !value.children && Number.isFinite(parsed) && !value.text.startsWith('0x')) {
      numbers.set(path, parsed);
    }
  }

  return numbers;
}

/**
 * Adds the latest reading of every number to its history, which keeps the last readings only.
 *
 * @param {Map<string, number[]>} history The readings by path, changed in place.
 * @param {Map<string, number>} numbers The newest readings, see numericValues.
 * @param {number} [limit] How many readings are kept of each number.
 */
export function appendHistory(history, numbers, limit = HISTORY_POINTS) {
  for (const [path, value] of numbers) {
    const values = history.get(path) ?? [];
    values.push(value);
    if (values.length > limit) {
      values.shift();
    }

    history.set(path, values);
  }
}

/**
 * The lowest, the highest and the latest of some readings.
 *
 * @param {number[]} values The readings, at least one.
 * @returns {{ min: number, max: number, last: number }} The summary.
 */
export function summarizeSeries(values) {
  return { min: Math.min(...values), max: Math.max(...values), last: values.at(-1) };
}

/**
 * The paths whose text is different now. A path that did not exist before is not a change, it appeared.
 *
 * @param {Map<string, string>} before The parts of the entity earlier, see flatten.
 * @param {Map<string, string>} after The parts of the entity now.
 * @returns {string[]} The paths that changed.
 */
export function changedPaths(before, after) {
  const changed = [];
  for (const [path, text] of after) {
    if (before.has(path) && before.get(path) !== text) {
      changed.push(path);
    }
  }

  return changed;
}

/**
 * A value as plain data, for copying into a bug report: structs become objects, collections arrays, numbers numbers.
 *
 * @param {object} value An inspected value as the server describes it.
 * @returns {*} The plain value.
 */
export function toPlain(value) {
  switch (value.kind) {
    case 'Struct':
      return Object.fromEntries((value.children ?? []).map(child => [child.name, toPlain(child)]));
    case 'Collection':
      return (value.children ?? []).map(toPlain);
    case 'Number': {
      const parsed = Number(value.text);
      return Number.isFinite(parsed) && !value.text.startsWith('0x') ? parsed : value.text;
    }
    case 'Boolean':
      return value.text === 'true';
    case 'Null':
      return null;
    default:
      return value.text;
  }
}

/**
 * An entity as plain data.
 *
 * @param {object} details The entity as the server describes it.
 * @returns {object} The id, version and archetype of the entity and its components by name.
 */
export function detailsToPlain(details) {
  return {
    entity: details.id,
    version: details.version,
    archetype: details.archetype,
    components: Object.fromEntries(details.components.map(component => [component.name, toPlain(component.value)]))
  };
}

/**
 * The range shown by a page, as people count: '1–100 of 3,000'.
 *
 * @param {{ total: number, skip: number, items: object[] }} page A page of entities.
 * @returns {string} The text.
 */
export function pageRange(page) {
  if (page.total === 0) {
    return 'No entities';
  }

  const from = page.skip + 1;
  const to = page.skip + page.items.length;
  return `${number(from)}–${number(to)} of ${number(page.total)}`;
}

/**
 * Reads an address like '#entities/7.2': the view, and the entity if there is one. Anything else gives no entity.
 *
 * @param {string} hash The hash of the address of the page.
 * @returns {{ view: string, entity: { id: number, version: number }|null }} The view and the entity.
 */
export function parseHash(hash) {
  const [view, rest] = hash.replace(/^#/, '').split('/');
  const match = /^(\d+)\.(\d+)$/.exec(rest ?? '');
  return { view, entity: match ? { id: Number(match[1]), version: Number(match[2]) } : null };
}

/**
 * The address of a view, and of an entity in it. Only the entity view has entities.
 *
 * @param {string} view The id of the view.
 * @param {{ id: number, version: number }|null} entity The selected entity.
 * @returns {string} The hash.
 */
export function hashFor(view, entity) {
  return view === 'entities' && entity ? `#entities/${entity.id}.${entity.version}` : `#${view}`;
}

/**
 * The values of an entity that have no parts of their own: path to text, for example 'Position/Vector2/X' to '1.5'.
 *
 * @param {object} details The entity as the server describes it.
 * @returns {Map<string, string>} The text of every leaf by its path.
 */
function leafValues(details) {
  const leaves = new Map();
  for (const [path, value] of walkDetails(details)) {
    if (!value.children || value.children.length === 0) {
      leaves.set(path, value.text);
    }
  }

  return leaves;
}

/**
 * How two entities differ. A row is a value of a component both have, fields of nested structs are written 'Vector2.X'.
 *
 * @param {object} left The first entity as the server describes it.
 * @param {object} right The second entity.
 * @returns {{ rows: { component: string, field: string, left: string, right: string, equal: boolean }[], onlyLeft: string[], onlyRight: string[] }}
 *   The values both have, and the names of the components that only one of them has.
 */
export function compareEntities(left, right) {
  const leftNames = new Set(left.components.map(component => component.name));
  const rightNames = new Set(right.components.map(component => component.name));
  const leftLeaves = leafValues(left);
  const rightLeaves = leafValues(right);
  const rows = [];

  for (const [path, leftText] of leftLeaves) {
    const [component, ...parts] = path.split('/');
    if (rightNames.has(component) && rightLeaves.has(path)) {
      const rightText = rightLeaves.get(path);
      rows.push({ component, field: parts.join('.') || component, left: leftText, right: rightText, equal: leftText === rightText });
    }
  }

  return {
    rows,
    onlyLeft: [...leftNames].filter(name => !rightNames.has(name)),
    onlyRight: [...rightNames].filter(name => !leftNames.has(name))
  };
}
