/** How one component lies in memory: its bytes as a bar, the fields in a table, and what the layout means for the processor. */

import { h } from '../lib/dom.js';
import { icon } from '../lib/icons.js';
import { cacheLineMarks, describeLayout, fieldRows, layoutParts, rulerTicks } from '../lib/layout.js';
import { vizVar } from '../lib/palette.js';

/** A part wider than this share of the bar has room for its name. */
const LABEL_SHARE = 0.12;

/**
 * The detail of a row of the component table.
 *
 * @param {object} component The component as the server describes it.
 * @returns {HTMLElement} The picture, the field table and the notes.
 */
export function componentLayout(component) {
  const { layout } = component;
  if (layout === null) {
    return h('p', { class: 'faint layout-none' }, 'The layout of this type can not be found out.');
  }

  return h('div', { class: 'layout' },
    h('div', { class: 'layout-map' },
      bar(layout),
      ruler(layout.size)),
    h('div', { class: 'layout-columns' },
      fieldTable(layout),
      h('div', { class: 'layout-notes' },
        h('ul', {}, describeLayout(layout).map(statement =>
          h('li', { 'data-tone': statement.tone }, icon(statement.tone === 'warn' ? 'warning' : statement.tone === 'ok' ? 'check' : 'info'), statement.text))),
        component.reorderSavings > 0
          ? h('p', { class: 'layout-tip' }, `Declaring the fields from the largest to the smallest would save ${component.reorderSavings} B per entity.`)
          : null)));
}

/** The bytes as one bar: a part for every field, hatched parts for the bytes nobody uses, and a line where a cache line ends. */
function bar(layout) {
  const parts = layoutParts(layout);

  return h('div', { class: 'layout-bar', role: 'img', 'aria-label': `The ${layout.size} bytes of the component: ${parts.map(partText).join(', ')}` },
    parts.map(part => h('span', {
      class: 'layout-part',
      'data-kind': part.kind,
      'data-reference': part.isReference ? 'true' : null,
      style: { flexGrow: part.size, ...(part.kind === 'field' ? { backgroundColor: vizVar(part.name) } : {}) },
      title: partText(part)
    }, part.size / layout.size > LABEL_SHARE && part.kind === 'field' ? part.name : null)),
    cacheLineMarks(layout.size).map(offset => h('span', { class: 'layout-line', style: { left: `${(offset / layout.size) * 100}%` }, title: `Cache line ends at byte ${offset}` })));
}


/**
 * Says what a part of the bar is, for its tooltip and for screen readers.
 *
 * @param {object} part A part, see layoutParts.
 * @returns {string} The text.
 */
function partText(part) {
  return part.kind === 'gap'
    ? `${part.size} unused ${part.size === 1 ? 'byte' : 'bytes'} at ${part.offset}`
    : `${part.name}: ${part.size} ${part.size === 1 ? 'byte' : 'bytes'} at ${part.offset}${part.isReference ? ', a reference' : ''}`;
}

/**
 * The offsets below the bar.
 *
 * @param {number} size The size of the component in bytes.
 * @returns {HTMLElement} The ruler.
 */
function ruler(size) {
  return h('div', { class: 'layout-ruler', 'aria-hidden': 'true' },
    rulerTicks(size).map(offset => h('span', { style: { left: `${(offset / size) * 100}%` } }, offset)));
}

/**
 * The fields with offset and size, the fields of nested structs below their struct.
 *
 * @param {object} layout The layout as the server describes it.
 * @returns {HTMLElement} The table.
 */
function fieldTable(layout) {
  const rows = fieldRows(layout);

  return h('table', { class: 'data-table layout-table', 'aria-label': 'Fields' },
    h('thead', {}, h('tr', {}, ['Offset', 'Size', 'Field', 'Type'].map((title, index) => h('th', { class: index < 2 ? 'num' : null }, title)))),
    h('tbody', {}, rows.map(row => h('tr', {},
      h('td', { class: 'num mono' }, row.offset),
      h('td', { class: 'num mono' }, row.size),
      h('td', {}, h('span', { style: { paddingLeft: `${row.depth * 1.25}rem` } }, row.name, row.isReference ? h('span', { class: 'kind' }, 'reference') : null)),
      h('td', { class: 'faint mono' }, row.type)))));
}
