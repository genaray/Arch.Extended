/** Two pinned entities side by side: what differs between them. */

import { h } from '../lib/dom.js';
import { compareEntities, entityKey } from '../lib/entities.js';
import { icon } from '../lib/icons.js';
import { dataTable, emptyState, section } from '../lib/ui.js';

const MAX_PINNED = 2;

/**
 * Pins an entity for comparing. At most two are pinned at a time, a third replaces the one that was pinned first.
 * The change belongs inside of ctx.set.
 *
 * @param {object} ctx The context of the dashboard.
 * @param {{ id: number, version: number }} entity The entity.
 */
export function togglePin(ctx, entity) {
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
export function comparePanel(ctx) {
  const { pinned, showEqual } = ctx.ui.entities;
  const [left, right] = pinned.map(entity => ctx.store.pinned.get(entityKey(entity.id, entity.version)));

  return section(
    {
      title: 'Compare',
      hint: pinned.length < MAX_PINNED ? 'Pin a second entity to see how the two differ.' : 'The values that differ. Pinned entities are read live.',
      flush: true,
      actions: [
        h('button', { class: 'btn btn--sm', type: 'button', 'aria-pressed': String(showEqual), onClick: () => ctx.set(() => { ctx.ui.entities.showEqual = !showEqual; }) }, 'Show equal values'),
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
    componentNotes(names, onlyLeft, onlyRight),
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
function componentNotes(names, onlyLeft, onlyRight) {
  const notes = [
    onlyLeft.length > 0 ? `Only ${names[0]} has: ${onlyLeft.join(', ')}.` : null,
    onlyRight.length > 0 ? `Only ${names[1]} has: ${onlyRight.join(', ')}.` : null
  ].filter(Boolean);

  return notes.length === 0 ? null : h('div', { class: 'compare-notes' }, notes.map(note => h('p', {}, note)));
}
