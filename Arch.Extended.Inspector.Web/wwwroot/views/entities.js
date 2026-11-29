/** The entities: a filterable list of the entities of the game, and an inspector with the components of the selected one, where it is stored and how its numbers move. */

import { h } from '../lib/dom.js';
import { icon } from '../lib/icons.js';
import { CHANGE_MARK_MS, detailsToPlain, entityKey, pageRange, summarizeSeries } from '../lib/entities.js';
import { sparkline } from '../lib/charts.js';
import { bytes, number } from '../lib/format.js';
import { toggleMember } from '../lib/model.js';
import { badge, copy, dataTable, emptyState, section, segmented, snapshotNotice } from '../lib/ui.js';
import { comparePanel, togglePin } from './entity-compare.js';
import { filterBar } from './entity-filters.js';

const PAGE_SIZES = [50, 100, 200, 500];
const OPEN_DEPTH = 2;
const COURSE_WIDTH = 360;
const COURSE_HEIGHT = 44;

const COLUMNS = [
  { key: 'id', title: 'Entity', className: 'nowrap', render: item => h('span', { class: 'mono' }, `#${item.id}`, h('span', { class: 'faint' }, ` v${item.version}`)) },
  { key: 'archetype', title: 'Components', render: item => item.archetype },
  { key: 'place', title: 'Chunk · slot', className: 'nowrap mono faint', hint: 'Where Arch stores the entity: the chunk of its archetype, and the position inside that chunk', render: item => `${item.chunk} · ${item.slot}` }
];

/**
 * Renders the view. A saved snapshot has no entities, so it shows a notice instead.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  if (ctx.ui.recording) {
    return snapshotNotice('Entities');
  }

  return h('div', { class: 'entities-layout' }, listPanel(state, ctx), h('div', { class: 'inspector' }, inspectorPanel(ctx)));
}

// ---- The list --------------------------------------------------------------------------------

/**
 * The panel with the filter bar, the list of entities and the pager.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function listPanel(state, ctx) {
  const { query, selected } = ctx.ui.entities;
  const { page, error } = ctx.store.entities;

  return section(
    {
      title: 'Entities',
      hint: page ? `${pageRange(page)} · ${page.archetypeCount === 1 ? '1 archetype' : `${number(page.archetypeCount)} archetypes`}` : 'Asking the game…',
      flush: true
    },
    filterBar(state, ctx),
    error ? banner('danger', error) : null,
    page?.truncated ? banner('warn', `Only the first ${number(page.total)} entities were checked against the values, so the list may be incomplete. Narrow it down with components first.`) : null,
    page
      ? page.items.length === 0
        ? emptyState('No entity matches the filters.', 'search')
        : dataTable({
            label: 'Entities',
            columns: COLUMNS,
            rows: page.items,
            rowKey: item => entityKey(item.id, item.version),
            selectedKey: selected ? entityKey(selected.id, selected.version) : null,
            onSelect: item => selectEntity(ctx, item)
          })
      : error ? null : emptyState('Loading entities…', 'list'),
    pager(page, query, ctx));
}

/**
 * Selects an entity of the list and asks the game for its values at once.
 *
 * @param {object} ctx The context of the dashboard.
 * @param {{ id: number, version: number }} item The entity.
 */
function selectEntity(ctx, item) {
  ctx.set(() => {
    ctx.ui.entities.selected = { id: item.id, version: item.version };
    ctx.ui.entities.mode = 'inspect';
  });
  ctx.refresh();
}

/**
 * The buttons that page through the list and choose how many entities a page holds.
 *
 * @param {object|null} page The page of entities, null while it loads.
 * @param {object} query The query of the list.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The pager.
 */
function pager(page, query, ctx) {
  const from = query.skip;
  const hasNext = page ? from + page.items.length < page.total : false;
  const go = skip => ctx.query(next => { next.skip = Math.max(0, skip); }, { keepSkip: true });

  return h('div', { class: 'pager' },
    h('button', { class: 'btn btn--sm', type: 'button', disabled: from === 0, onClick: () => go(from - query.take) }, 'Previous'),
    h('button', { class: 'btn btn--sm', type: 'button', disabled: !hasNext, onClick: () => go(from + query.take) }, 'Next'),
    h('span', { class: 'spacer' }),
    h('span', {}, 'Per page'),
    segmented({ label: 'Entities per page', options: PAGE_SIZES.map(size => ({ value: size, label: String(size) })), value: query.take, onChange: size => ctx.query(next => { next.take = size; }) }));
}

/**
 * A message above the list.
 *
 * @param {'warn'|'danger'} tone The meaning.
 * @param {string} text The message.
 * @returns {HTMLElement} The banner.
 */
function banner(tone, text) {
  return h('div', { class: 'banner', 'data-tone': tone, role: 'status' }, icon('warning'), text);
}

// ---- The inspector ----------------------------------------------------------------------------

/**
 * The panel next to the list: the comparison if entities are pinned, the components of the selected entity, or a hint to select one.
 *
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function inspectorPanel(ctx) {
  const { selected, live, pinned, mode } = ctx.ui.entities;
  const entity = ctx.store.entity;

  if (mode === 'compare' && pinned.length > 0) {
    return comparePanel(ctx);
  }

  if (!selected) {
    return section({ title: 'Inspector', hint: 'Look into the components of an entity' },
      emptyState('Select an entity in the list to see its components. Values that change while you watch are marked.', 'box'));
  }

  const details = entity.details;
  const json = details ? JSON.stringify(detailsToPlain(details), null, 2) : '';

  return section(
    {
      title: `Entity #${selected.id}`,
      hint: details?.archetype ?? 'Asking the game…',
      flush: true,
      actions: [
        badge(`version ${selected.version}`, 'info'),
        h('button', { class: 'btn btn--sm', type: 'button', 'aria-pressed': String(live), title: 'Ask the game for new values every half second', onClick: () => { ctx.set(() => { ctx.ui.entities.live = !live; }); ctx.refresh(); } },
          h('span', { class: 'status-dot', style: { background: live ? 'var(--ok)' : 'var(--text-faint)' } }), live ? 'Live' : 'Frozen'),
        pinButton(ctx, selected, pinned),
        h('button', { class: 'btn btn--sm', type: 'button', disabled: !details, onClick: () => copy(json) }, icon('copy'), 'Copy JSON'),
        h('button', { class: 'btn btn--quiet btn--icon', type: 'button', 'aria-label': 'Close the inspector', onClick: () => ctx.set(() => { ctx.ui.entities.selected = null; }) }, icon('x'))
      ]
    },
    entity.status === 'gone' ? banner('warn', 'This entity was destroyed, or its id now belongs to another entity. The last known values are shown.') : null,
    entity.status === 'error' ? banner('danger', entity.error) : null,
    details ? storage(details, ctx) : null,
    details ? details.components.map(component => componentSection(component, ctx, entity)) : emptyState(entity.status === 'error' ? 'The entity could not be read.' : 'Loading…', 'box'));
}

/** Pins the entity for a comparison. With something pinned, the same place leads to the comparison. */
function pinButton(ctx, selected, pinned) {
  const isPinned = pinned.some(entity => entity.id === selected.id && entity.version === selected.version);

  return [
    h('button', {
      class: 'btn btn--sm', type: 'button', 'aria-pressed': String(isPinned), title: 'Pin this entity to compare it with another one',
      onClick: () => ctx.set(() => togglePin(ctx, selected))
    }, icon('pin'), isPinned ? 'Pinned' : 'Pin'),
    pinned.length > 0
      ? h('button', { class: 'btn btn--sm', type: 'button', onClick: () => ctx.set(() => { ctx.ui.entities.mode = 'compare'; }) }, `Compare ${pinned.length}`)
      : null
  ];
}

/**
 * One component of the entity as a tree of its fields, which can be collapsed.
 *
 * @param {object} component The component as the server describes it.
 * @param {object} ctx The context of the dashboard.
 * @param {object} entity The entity the poller keeps up to date, see store.entity.
 * @returns {HTMLElement} The section.
 */
function componentSection(component, ctx, entity) {
  const { closed } = ctx.ui.entities;
  const open = !closed.has(component.name);
  const fields = component.value.children ?? [];

  return h('div', { class: 'component' },
    h('button', {
      class: 'component-head', type: 'button', 'aria-expanded': String(open), 'data-focus-key': `component-${component.name}`,
      onClick: () => ctx.set(() => toggleMember(closed, component.name))
    }, icon('chevron-down'), component.name, h('span', { class: 'component-size' }, `${component.byteSize} B`)),
    open
      ? h('div', { class: 'tree', role: 'tree', 'aria-label': component.name },
          fields.length === 0 ? h('p', { class: 'faint', style: { padding: '0 0.5rem' } }, 'No fields') : fields.flatMap(field => treeRows(field, component.name, 0, ctx, entity)))
      : null);
}

/** One row for a value and, if it is opened, the rows of its parts. A number can be watched, then its course is drawn below it. */
function treeRows(value, parentPath, depth, ctx, entity) {
  const path = `${parentPath}/${value.name}`;
  const parts = value.children ?? [];
  const toggled = ctx.ui.entities.toggled;
  const open = parts.length > 0 && (depth + 1 < OPEN_DEPTH) !== toggled.has(path);
  const changedAt = entity.changes.get(path);
  const mark = changedAt === undefined ? {} : { class: 'tree-value changed', style: { animationDelay: `-${Math.min(CHANGE_MARK_MS, Date.now() - changedAt)}ms` } };
  const watchable = value.kind === 'Number' && parts.length === 0;
  const watched = watchable && ctx.ui.entities.watched.has(path);

  const row = h('div', { class: 'tree-row', role: 'treeitem', 'aria-expanded': parts.length > 0 ? String(open) : null },
    h('div', { class: 'tree-name', style: { paddingLeft: `${depth}rem` } },
      parts.length > 0
        ? h('button', {
            class: 'tree-toggle', type: 'button', 'aria-expanded': String(open), 'aria-label': `${open ? 'Collapse' : 'Expand'} ${value.name}`, 'data-focus-key': `toggle-${path}`,
            onClick: () => ctx.set(() => toggleMember(toggled, path))
          }, icon('chevron-down'))
        : h('span', { class: 'tree-spacer' }),
      value.name,
      watchable ? watchButton(path, value.name, watched, ctx) : null),
    h('div', { class: 'tree-type', title: value.type }, value.type),
    h('div', { class: 'tree-value', 'data-kind': value.kind, ...mark }, value.truncated && value.kind !== 'Text' ? `${value.text} (cut off)` : value.text));

  const rows = [row];
  if (watched) {
    rows.push(course(entity.history.get(path) ?? [], depth));
  }

  return open ? [...rows, ...parts.flatMap(part => treeRows(part, path, depth + 1, ctx, entity))] : rows;
}

/**
 * The button that draws the course of a number.
 *
 * @param {string} path The path of the number.
 * @param {string} name The name of the number.
 * @param {boolean} watched Whether the course is drawn.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The button.
 */
function watchButton(path, name, watched, ctx) {
  const watching = ctx.ui.entities.watched;

  return h('button', {
    class: 'tree-watch',
    type: 'button',
    'aria-pressed': String(watched),
    'aria-label': `${watched ? 'Stop watching' : 'Watch'} ${name}`,
    title: watched ? 'Stop drawing the course of this value' : 'Draw the course of this value over the last minute',
    'data-focus-key': `watch-${path}`,
    onClick: () => ctx.set(() => toggleMember(watching, path))
  }, icon('chart'));
}

/** The course of a number as a line, with its range, so a value that drifts or jumps is seen at a glance. */
function course(values, depth) {
  const { min, max, last } = values.length > 0 ? summarizeSeries(values) : { min: 0, max: 0, last: 0 };
  const readable = value => String(Number(value.toPrecision(5)));

  return h('div', { class: 'tree-course', style: { marginLeft: `${depth + 1.75}rem` } },
    values.length < 2 ? h('span', { class: 'faint' }, 'Collecting readings…') : sparkline(values, { width: COURSE_WIDTH, height: COURSE_HEIGHT }),
    values.length < 2 ? null : h('span', { class: 'tree-course-range faint' }, `${readable(min)} to ${readable(max)}, now ${readable(last)}`));
}

// ---- Where the entity is stored -----------------------------------------------------------------

/**
 * Where Arch keeps the entity: its chunk and slot, and how full that chunk is.
 *
 * @param {object} details The entity as the server describes it.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The block.
 */
function storage(details, ctx) {
  const { storage: place } = details;
  const fill = place.chunkEntities / place.chunkCapacity;
  const componentTypes = details.components.map(component => component.fullName);

  return h('div', { class: 'storage' },
    h('div', { class: 'storage-head' },
      h('span', { class: 'storage-title' }, 'Memory'),
      h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick: () => ctx.showEntities(componentTypes) }, icon('list'), 'Entities with these components')),
    h('dl', { class: 'facts' },
      fact('Chunk', `${place.chunk + 1} of ${number(place.chunkCount)}`),
      fact('Slot', `${number(place.slot)} of ${number(place.chunkCapacity)}`),
      fact('Same archetype', number(place.archetypeEntities)),
      fact('Per entity', bytes(place.bytesPerEntity)),
      fact('Chunk size', bytes(place.chunkSizeBytes))),
    h('div', { class: 'chunk-bar', role: 'img', 'aria-label': `Slot ${place.slot} in a chunk that is ${Math.round(fill * 100)} percent full` },
      h('div', { class: 'chunk-fill', style: { width: `${fill * 100}%` } }),
      h('div', { class: 'chunk-marker', style: { left: `${((place.slot + 0.5) / place.chunkCapacity) * 100}%` } })),
    h('p', { class: 'storage-caption faint' }, `This chunk holds ${number(place.chunkEntities)} of ${number(place.chunkCapacity)} entities. Entities in one chunk are read together.`));
}

/** One figure with its name. */
function fact(label, value) {
  return h('div', { class: 'fact' }, h('dt', {}, label), h('dd', { class: 'mono' }, value));
}
