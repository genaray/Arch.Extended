/** What the dashboard says about how a component lies in memory. Pure functions, nothing here touches the page. */

import { percent } from './format.js';

/** The size of a cache line of the processors games run on, in bytes. */
export const CACHE_LINE_BYTES = 64;
const MAX_TICKS = 16;

/**
 * The bytes of a struct from the first to the last, as parts. A field that lies on bytes of an earlier one, as in a struct with an explicit layout,
 * only gets the bytes that are new, so the parts never overlap and add up to the size.
 *
 * @param {{ size: number, fields: object[], gaps: object[] }} layout The layout as the server describes it.
 * @returns {{ kind: 'field'|'gap', offset: number, size: number, name?: string, type?: string, isReference?: boolean, isStruct?: boolean }[]}
 *   The parts in the order of their bytes, fields carry their name and type.
 */
export function layoutParts(layout) {
  const parts = [];
  let covered = 0;

  const fieldParts = [...layout.fields].sort((left, right) => left.offset - right.offset);
  for (const field of fieldParts) {
    if (field.offset > covered) {
      parts.push({ kind: 'gap', offset: covered, size: field.offset - covered });
      covered = field.offset;
    }

    const end = field.offset + field.size;
    if (end > covered) {
      parts.push({ kind: 'field', offset: covered, size: end - covered, name: field.name, type: field.type, isReference: field.isReference, isStruct: field.inner !== null });
      covered = end;
    }
  }

  if (layout.size > covered) {
    parts.push({ kind: 'gap', offset: covered, size: layout.size - covered });
  }

  return parts;
}

/**
 * The places of the borders of cache lines inside a struct that is larger than one: 64, 128 and so on.
 *
 * @param {number} size The size of the struct in bytes.
 * @returns {number[]} The offsets of the borders.
 */
export function cacheLineMarks(size) {
  const marks = [];
  for (let offset = CACHE_LINE_BYTES; offset < size; offset += CACHE_LINE_BYTES) {
    marks.push(offset);
  }

  return marks;
}

/**
 * The places for the labels of the ruler under the bytes: round numbers, at most MAX_TICKS of them, the end included.
 *
 * @param {number} size The size of the struct in bytes.
 * @returns {number[]} The offsets to label.
 */
export function rulerTicks(size) {
  let step = 4;
  while (size / step > MAX_TICKS) {
    step *= 2;
  }

  const ticks = [];
  for (let offset = 0; offset < size; offset += step) {
    ticks.push(offset);
  }

  return [...ticks, size];
}

/**
 * The fields as rows of a table, with the fields of a struct right after it.
 * The offset of an inner field is from the start of its own struct, which is how the runtime tells it.
 *
 * @param {object} layout The layout as the server describes it.
 * @param {number} [depth=0] How deep the struct lies inside of the component. Only the recursion needs it.
 * @returns {{ depth: number, name: string, type: string, offset: number, size: number, isReference: boolean, isStruct: boolean }[]} The rows.
 */
export function fieldRows(layout, depth = 0) {
  return [...layout.fields]
    .sort((left, right) => left.offset - right.offset)
    .flatMap(field => [
      { depth, name: field.name, type: field.type, offset: field.offset, size: field.size, isReference: field.isReference, isStruct: field.inner !== null },
      ...(field.inner ? fieldRows(field.inner, depth + 1) : [])
    ]);
}

/**
 * What to know about a layout, in sentences: the padding, how it sits in cache lines, and whether it holds a reference.
 *
 * @param {object} layout The layout as the server describes it.
 * @returns {{ tone: 'ok'|'warn'|'info', text: string }[]} The statements.
 */
export function describeLayout(layout) {
  const statements = [];

  if (layout.paddingBytes > 0) {
    statements.push({ tone: 'warn', text: `${layout.paddingBytes} of ${layout.size} bytes are unused (${percent(layout.paddingBytes / layout.size)}). The processor reads them with the rest.` });
  } else if (layout.fields.length > 0) {
    statements.push({ tone: 'ok', text: 'Every byte is used.' });
  }

  statements.push(cacheStatement(layout));

  if (holdsReference(layout)) {
    statements.push({ tone: 'warn', text: 'Holds a reference, so the garbage collector has to scan every element.' });
  }

  return statements.filter(Boolean);
}

/**
 * Whether a field of the struct, or of a struct inside it, is a reference.
 *
 * @param {object} layout The layout as the server describes it.
 * @returns {boolean} True if there is a reference.
 */
function holdsReference(layout) {
  return layout.fields.some(field => field.isReference || (field.inner !== null && holdsReference(field.inner)));
}

/**
 * How the struct sits in cache lines, which decides how many cache lines an array of it touches.
 *
 * @param {object} layout The layout as the server describes it.
 * @returns {{ tone: string, text: string }} The statement.
 */
function cacheStatement(layout) {
  if (layout.size === 0) {
    return { tone: 'info', text: 'Holds no data, it only marks an entity.' };
  }

  if (layout.fitsCacheLines) {
    return { tone: 'ok', text: `${layout.elementsPerCacheLine} elements fill a cache line exactly, none of them straddles two.` };
  }

  if (layout.elementsPerCacheLine > 0) {
    return { tone: 'info', text: `${layout.elementsPerCacheLine} elements fit into a cache line, but some straddle two, which costs a second line.` };
  }

  return { tone: 'info', text: `One element spans ${Math.ceil(layout.size / CACHE_LINE_BYTES)} cache lines.` };
}
