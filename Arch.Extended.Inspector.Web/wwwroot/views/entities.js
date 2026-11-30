/**
 * The entities: a filterable list of the entities of the game next to an inspector (entity-inspector.js) for the selected one.
 * A saved snapshot has no entities, so it shows a notice instead.
 */

import { h } from '../lib/dom.js';
import { entityKey, pageRange } from '../lib/entity-queries.js';
import { number } from '../lib/format.js';
import { dataTable } from '../lib/table.js';
import { banner, emptyState, section, segmented, snapshotNotice } from '../lib/components.js';
import { filterBar } from './entity-filters.js';
import { inspectorPanel } from './entity-inspector.js';

const PAGE_SIZES = [50, 100, 200, 500];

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
