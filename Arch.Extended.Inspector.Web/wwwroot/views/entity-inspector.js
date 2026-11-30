/**
 * The inspector next to the entity list: the components of the selected entity as a tree whose changing values are marked, where Arch stores it,
 * and the comparison of two pinned entities, which takes the place of the entity while it is open.
 */

import { h } from '../lib/dom.js';
import { icon } from '../lib/icons.js';
import { CHANGE_MARK_MS, compareEntities, detailsToPlain, entityKey, summarizeSeries } from '../lib/entity-queries.js';
import { sparkline } from '../lib/charts.js';
import { bytes, number } from '../lib/format.js';
import { dataTable } from '../lib/table.js';
import { badge, banner, copy, emptyState, section, toggleButton, toggleMember } from '../lib/components.js';

const OPEN_DEPTH = 2;
const COURSE_WIDTH = 360;
const COURSE_HEIGHT = 44;
const MAX_PINNED = 2;

/**
 * The panel next to the list: the comparison if entities are pinned, the components of the selected entity, or a hint to select one.
 *
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
export function inspectorPanel(ctx) {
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
        toggleButton({ pressed: live, title: 'Ask the game for new values every half second', onClick: () => { ctx.set(() => { ctx.ui.entities.live = !live; }); ctx.refresh(); } },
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
    toggleButton({
      pressed: isPinned,
      title: 'Pin this entity to compare it with another one',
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

// ---- Where the entity is stored ---------------------------------------------------------------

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


// ---- Comparing two entities -------------------------------------------------------------------

/**
 * Pins an entity for comparing. At most two are pinned at a time, a third replaces the one that was pinned first.
 * The change belongs inside of ctx.set.
 *
 * @param {object} ctx The context of the dashboard.
 * @param {{ id: number, version: number }} entity The entity.
 */
function togglePin(ctx, entity) {
  const pinned = ctx.ui.entities.pinned;
  const at = pinned.findIndex(candidate => candidate.id === entity.id && candidate.version === entity.version);

  if (at >= 0) {
    pinned.splice(at, 1);
  } else {
    pinned.push({ id: entity.id, version: entity.version });
    if (pinned.length > MAX_PINNED) {
      pinned.shift();
    }
  }

  if (pinned.length === 0) {
    ctx.ui.entities.mode = 'inspect';
  }
}

/**
 * The panel that compares the pinned entities.
 *
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function comparePanel(ctx) {
  const { pinned, showEqual } = ctx.ui.entities;
  const [left, right] = pinned.map(entity => ctx.store.pinned.get(entityKey(entity.id, entity.version)));

  return section(
    {
      title: 'Compare',
      hint: pinned.length < MAX_PINNED ? 'Pin a second entity to see how the two differ.' : 'The values that differ. Pinned entities are read live.',
      flush: true,
      actions: [
        toggleButton({ pressed: showEqual, onClick: () => ctx.set(() => { ctx.ui.entities.showEqual = !showEqual; }) }, 'Show equal values'),
        h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick: () => ctx.set(() => { ctx.ui.entities.mode = 'inspect'; }) }, icon('chevron-left'), 'Back to the entity')
      ]
    },
    h('div', { class: 'pinned-chips' }, pinned.map(entity => pinChip(entity, ctx))),
    pinned.length < MAX_PINNED || !left?.details || !right?.details
      ? emptyState(pinned.length < MAX_PINNED ? 'Select another entity in the list and pin it.' : 'Reading the entities…', 'list')
      : differences(pinned, left, right, showEqual));
}

/**
 * A pinned entity with a button that unpins it.
 *
 * @param {{ id: number, version: number }} entity The entity.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The chip.
 */
function pinChip(entity, ctx) {
  const label = `#${entity.id} v${entity.version}`;

  return h('span', { class: 'chip', 'data-mode': 'where' },
    label,
    h('button', {
      class: 'btn btn--quiet btn--icon', type: 'button', 'aria-label': `Unpin ${label}`, 'data-focus-key': `unpin-${label}`,
      onClick: () => ctx.set(() => togglePin(ctx, entity))
    }, icon('x')));
}

/**
 * The table of the values the entities differ in, or all values if showEqual is set.
 *
 * @param {{ id: number }[]} pinned The two pinned entities.
 * @param {object} left The first entity as the poller keeps it, with its details.
 * @param {object} right The second entity.
 * @param {boolean} showEqual Whether values that are equal are listed too.
 * @returns {HTMLElement} The table.
 */
function differences(pinned, left, right, showEqual) {
  const { rows, onlyLeft, onlyRight } = compareEntities(left.details, right.details);
  const shown = showEqual ? rows : rows.filter(row => !row.equal);
  const names = pinned.map(entity => `#${entity.id}`);
  const columns = [
    { key: 'field', title: 'Value', render: row => h('span', {}, h('span', { class: 'faint' }, `${row.component}.`), row.field) },
    { key: 'left', title: names[0], className: 'mono', render: row => h('span', { class: row.equal ? '' : 'differs' }, row.left) },
    { key: 'right', title: names[1], className: 'mono', render: row => h('span', { class: row.equal ? '' : 'differs' }, row.right) }
  ];

  return h('div', {},
    onlyOneHas(names, onlyLeft, onlyRight),
    shown.length === 0
      ? emptyState(rows.length === 0 ? 'They have no component in common.' : 'All values of the components they share are equal.', 'check')
      : dataTable({ label: 'Differences', columns, rows: shown }));
}

/**
 * The components that only one of the entities has.
 *
 * @param {string[]} names The names of the two entities.
 * @param {string[]} onlyLeft The components only the first has.
 * @param {string[]} onlyRight The components only the second has.
 * @returns {HTMLElement|null} The notes, nothing if both have the same components.
 */
function onlyOneHas(names, onlyLeft, onlyRight) {
  const notes = [
    onlyLeft.length > 0 ? `Only ${names[0]} has: ${onlyLeft.join(', ')}.` : null,
    onlyRight.length > 0 ? `Only ${names[1]} has: ${onlyRight.join(', ')}.` : null
  ].filter(Boolean);

  return notes.length === 0 ? null : h('div', { class: 'compare-notes' }, notes.map(note => h('p', {}, note)));
}
