/**
 * The world: how the memory is spent, one part at a time as chosen by the tabs: a treemap, tables of archetypes and components, the archetype graph
 * and the chunks. A component of the table can be opened to see how its bytes lie in memory. The graph and the chunks are in world-graph.js.
 */

import { h, svg } from '../lib/dom.js';
import { treemap } from '../lib/chart-math.js';
import { CACHE_LINE_BYTES, cacheLineMarks, describeLayout, fieldRows, layoutParts, rulerTicks } from '../lib/component-layout.js';
import { bytes, clipEnd, number, percent, plural } from '../lib/format.js';
import { icon } from '../lib/icons.js';
import { dataTable, meterCell } from '../lib/table.js';
import { vizVar } from '../lib/theme.js';
import { emptyState, note, section, segmented, tabs, toggleMember } from '../lib/components.js';
import { chunkBody, graphBody } from './world-graph.js';

const MAP_WIDTH = 1000;
const MAP_HEIGHT = 320;
const MIN_LABELED_WIDTH = 70;
const MIN_LABELED_HEIGHT = 24;
const CHARACTER_WIDTH = 7.5;

/** A part wider than this share of the bar has room for its name. */
const LABEL_SHARE = 0.12;

/** An archetype that uses less of its memory than this is shown as a warning, as the advisor reports it as sparse. */
const SPARSE_FILL_RATIO = 0.25;

const MODES = [{ value: 'component', label: 'By component' }, { value: 'archetype', label: 'By archetype' }];

const ARCHETYPE_COLUMNS = [
  { key: 'label', title: 'Archetype', value: row => row.label, render: row => h('span', { class: 'cell-name', title: row.components.join(', ') }, row.label) },
  { key: 'entities', title: 'Entities', numeric: true, value: row => row.entities, render: row => number(row.entities) },
  { key: 'chunks', title: 'Chunks', numeric: true, value: row => row.chunks, render: row => number(row.chunks) },
  { key: 'fill', title: 'Fill', className: 'fill', hint: 'How much of the allocated memory holds entities', value: row => row.fillRatio, render: row => meterCell(row.fillRatio, percent(row.fillRatio), row.fillRatio < SPARSE_FILL_RATIO ? 'warn' : undefined) },
  { key: 'bytes', title: 'Per entity', numeric: true, value: row => row.bytesPerEntity, render: row => `${row.bytesPerEntity} B` },
  { key: 'allocated', title: 'Allocated', numeric: true, value: row => row.allocatedBytes, render: row => bytes(row.allocatedBytes) },
  { key: 'wasted', title: 'Unused', numeric: true, hint: 'Allocated memory that holds no entity', value: row => row.allocatedBytes - row.usedBytes, render: row => bytes(row.allocatedBytes - row.usedBytes) },
  { key: 'changes', title: 'Changes', numeric: true, hint: 'Entities created, destroyed or moved in or out so far', value: row => row.version, render: row => number(row.version) }
];

/** The last column of the archetype table: a button that shows the entities of the archetype. Built when the table is, because it needs the context. */
function showEntitiesColumn(ctx) {
  return {
    key: 'show',
    title: '',
    numeric: true,
    render: row => h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick: () => ctx.showEntities(row.componentTypes) }, 'Show entities')
  };
}

const COMPONENT_COLUMNS = [
  { key: 'name', title: 'Component', value: row => row.name },
  { key: 'size', title: 'Size', numeric: true, value: row => row.byteSize, render: row => `${row.byteSize} B` },
  { key: 'entities', title: 'Entities', numeric: true, value: row => row.entities, render: row => number(row.entities) },
  { key: 'archetypes', title: 'Archetypes', numeric: true, value: row => row.archetypes, render: row => number(row.archetypes) },
  { key: 'allocated', title: 'Allocated', numeric: true, value: row => row.allocatedBytes, render: row => bytes(row.allocatedBytes) },
  { key: 'notes', title: 'Notes', render: componentNotes }
];

/** The parts of the world page. Each says what it is, what to know before reading it, and how to build it. */
const WORLD_TABS = [
  {
    value: 'memory',
    label: 'Memory',
    title: 'Memory',
    hint: (world, ui) => `Chunks are ${bytes(world.chunkSizeBytes)} each. The area of a box is the memory allocated for it${ui.worldMode === 'archetype' ? ', the darker part is unused' : ''}.`,
    flush: false,
    body: (world, ctx) => [
      h('div', { class: 'body-toolbar' }, segmented({ label: 'Group memory', options: MODES, value: ctx.ui.worldMode, onChange: mode => ctx.set(() => { ctx.ui.worldMode = mode; }) })),
      memoryMap(world, ctx.ui.worldMode)
    ]
  },
  {
    value: 'archetypes',
    label: 'Archetypes',
    title: 'Archetypes',
    hint: () => 'Entities with the same components share an archetype and are stored next to each other.',
    flush: true,
    body: (world, ctx) => dataTable({
      label: 'Archetypes',
      columns: [...ARCHETYPE_COLUMNS, showEntitiesColumn(ctx)],
      rows: world.archetypeList,
      sort: ctx.ui.archetypeSort,
      onSort: sort => ctx.set(() => { ctx.ui.archetypeSort = sort; })
    })
  },
  {
    value: 'graph',
    label: 'Graph',
    title: 'Archetype graph',
    hint: () => 'Adding a component moves an entity one column to the right, removing one moves it left. Click an archetype to see its entities.',
    flush: false,
    body: graphBody
  },
  {
    value: 'chunks',
    label: 'Chunks',
    title: 'Chunks',
    hint: () => 'Every square is a chunk, a block of memory for the entities of one archetype. The fuller, the brighter. Only the last one of an archetype has room left.',
    flush: false,
    body: chunkBody
  },
  {
    value: 'components',
    label: 'Components',
    title: 'Components',
    hint: () => 'Every component type, and what it costs. Open one to see how it lies in memory.',
    flush: true,
    body: (world, ctx) => dataTable({
      label: 'Components',
      columns: COMPONENT_COLUMNS.map(column => (column.key === 'name' ? { ...column, render: row => componentName(row, ctx) } : column)),
      rows: world.componentList,
      sort: ctx.ui.componentSort,
      onSort: sort => ctx.set(() => { ctx.ui.componentSort = sort; }),
      rowDetail: row => (ctx.ui.expandedComponents.has(row.fullName) ? componentLayout(row) : null)
    })
  }
];

/**
 * Renders the view, one part at a time as chosen by the tabs.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  const { world } = state;
  const { ui } = ctx;
  const tab = WORLD_TABS.find(candidate => candidate.value === ui.worldTab) ?? WORLD_TABS[0];
  const actions = tabs({ label: 'World', options: WORLD_TABS.map(({ value, label }) => ({ value, label })), value: tab.value, onChange: value => ctx.set(() => { ui.worldTab = value; }) });

  return section(
    { title: tab.title, hint: tab.hint(world, ui), actions, flush: tab.flush },
    tab.body(world, ctx));
}

// ---- Memory -----------------------------------------------------------------------------------

/**
 * The treemap of the memory, by component or by archetype. The area of a box is the memory allocated for it.
 *
 * @param {object} world The world of the state.
 * @param {'component'|'archetype'} mode What the boxes stand for.
 * @returns {HTMLElement} The treemap or a message if there is no data.
 */
function memoryMap(world, mode) {
  const items = mode === 'archetype'
    ? world.archetypeList.map(archetype => ({
        name: archetype.label,
        value: archetype.allocatedBytes,
        unused: 1 - archetype.fillRatio,
        detail: `${plural(archetype.entities, 'entity', 'entities')}, ${bytes(archetype.allocatedBytes)} allocated, ${percent(archetype.fillRatio)} in use`
      }))
    : world.componentList.map(component => ({
        name: component.name,
        value: component.allocatedBytes,
        unused: component.allocatedBytes === 0 ? 0 : 1 - component.usedBytes / component.allocatedBytes,
        detail: `${component.byteSize} B for each of ${plural(component.entities, 'entity', 'entities')}, ${bytes(component.allocatedBytes)} allocated`
      }));

  const boxes = treemap(items, MAP_WIDTH, MAP_HEIGHT);
  if (boxes.length === 0) {
    return emptyState('The world holds no data yet.', 'layers');
  }

  return h('div', { class: 'treemap-frame' },
    svg('svg', { class: 'treemap', viewBox: `0 0 ${MAP_WIDTH} ${MAP_HEIGHT}`, role: 'img', 'aria-label': 'Memory of the world, the same numbers are in the tables below' },
      boxes.map(({ item, x, y, w, h: height }) => svg('g', {},
        svg('title', {}, `${item.name}\n${item.detail}`),
        svg('rect', { x: x + 1, y: y + 1, width: Math.max(0, w - 2), height: Math.max(0, height - 2), rx: 3, fill: vizVar(item.name) }),
        mode === 'archetype' ? unusedShade(x, y, w, height, item.unused) : null,
        w > MIN_LABELED_WIDTH && height > MIN_LABELED_HEIGHT ? svg('text', { class: 'treemap-label', x: x + 8, y: y + 20 }, fit(item.name, w - 12)) : null))));
}

/**
 * Darkens the part of a box that holds no entity, from the bottom up.
 *
 * @param {number} x The left edge of the box.
 * @param {number} y The top edge of the box.
 * @param {number} w The width of the box.
 * @param {number} height The height of the box.
 * @param {number} unused The unused share of the box, from 0 to 1.
 * @returns {SVGElement} The shade.
 */
function unusedShade(x, y, w, height, unused) {
  const shade = Math.max(0, Math.min(1, unused)) * (height - 2);
  return svg('rect', { class: 'treemap-unused', x: x + 1, y: y + height - 1 - shade, width: Math.max(0, w - 2), height: shade });
}

/**
 * Shortens a label so that it fits into a box of a width, at an average width of a character.
 *
 * @param {string} text The label.
 * @param {number} width The width available in pixels.
 * @returns {string} The label, cut if needed.
 */
function fit(text, width) {
  return clipEnd(text, Math.max(3, Math.floor(width / CHARACTER_WIDTH)));
}

// ---- Components -------------------------------------------------------------------------------

/** The name of a component, which opens to show its layout in memory. */
function componentName(row, ctx) {
  const open = ctx.ui.expandedComponents.has(row.fullName);
  const toggle = () => ctx.set(() => toggleMember(ctx.ui.expandedComponents, row.fullName));

  return h('button', { class: 'name-toggle cell-name', type: 'button', title: row.fullName, 'aria-expanded': String(open), 'data-focus-key': `component-${row.fullName}`, onClick: toggle }, icon('chevron-down'), row.name);
}

/**
 * What is worth knowing about a component: references, padding and size.
 *
 * @param {object} row The component.
 * @returns {HTMLElement} The cell content.
 */
function componentNotes(row) {
  return h('span', {},
    row.containsReferences ? note('warn', 'warning', 'Managed references', 'The garbage collector has to scan this component') : null,
    row.reorderSavings > 0 ? note('warn', 'warning', `${row.reorderSavings} B padding`, 'Declaring the fields from the largest to the smallest removes it') : null,
    row.byteSize > CACHE_LINE_BYTES ? note('muted', null, 'Larger than a cache line') : null);
}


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
      layoutBar(layout),
      layoutRuler(layout.size)),
    h('div', { class: 'layout-columns' },
      layoutTable(layout),
      h('div', { class: 'layout-notes' },
        h('ul', {}, describeLayout(layout).map(statement =>
          h('li', { 'data-tone': statement.tone }, icon(statement.tone === 'warn' ? 'warning' : statement.tone === 'ok' ? 'check' : 'info'), statement.text))),
        component.reorderSavings > 0
          ? h('p', { class: 'layout-tip' }, `Declaring the fields from the largest to the smallest would save ${component.reorderSavings} B per entity.`)
          : null)));
}

/** The bytes as one bar: a part for every field, hatched parts for the bytes nobody uses, and a line where a cache line ends. */
function layoutBar(layout) {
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
function layoutRuler(size) {
  return h('div', { class: 'layout-ruler', 'aria-hidden': 'true' },
    rulerTicks(size).map(offset => h('span', { style: { left: `${(offset / size) * 100}%` } }, offset)));
}

/**
 * The fields with offset and size, the fields of nested structs below their struct.
 *
 * @param {object} layout The layout as the server describes it.
 * @returns {HTMLElement} The table.
 */
function layoutTable(layout) {
  const rows = fieldRows(layout);

  return h('table', { class: 'data-table layout-table', 'aria-label': 'Fields' },
    h('thead', {}, h('tr', {}, ['Offset', 'Size', 'Field', 'Type'].map((title, index) => h('th', { class: index < 2 ? 'num' : null }, title)))),
    h('tbody', {}, rows.map(row => h('tr', {},
      h('td', { class: 'num mono' }, row.offset),
      h('td', { class: 'num mono' }, row.size),
      h('td', {}, h('span', { style: { paddingLeft: `${row.depth * 1.25}rem` } }, row.name, row.isReference ? h('span', { class: 'kind' }, 'reference') : null)),
      h('td', { class: 'faint mono' }, row.type)))));
}
