/** The filter bar of the entity list: chips for the filters in use, and the menu that adds one. */

import { h } from '../lib/dom.js';
import { filterCommands } from '../lib/command-palette.js';
import { describeWhere, emptyBuilder, operatorsFor, shortName } from '../lib/entity-queries.js';
import { icon } from '../lib/icons.js';
import { segmented } from '../lib/components.js';

const KINDS = [
  { value: 'with', label: 'Has' },
  { value: 'any', label: 'Any of' },
  { value: 'without', label: 'Without' },
  { value: 'where', label: 'Value' }
];

const MODE_WORDS = { with: 'has', any: 'any of', without: 'without' };
const MAX_LISTED = 60;

let closingInstalled = false;

/**
 * The bar above the entity list.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The bar.
 */
export function filterBar(state, ctx) {
  const components = [...state.world.componentList].sort((left, right) => left.name.localeCompare(right.name));
  const names = nameLabels(components);
  const { query, builder } = ctx.ui.entities;
  const used = Object.keys(MODE_WORDS).flatMap(mode => query[mode].map(name => ({ mode, name })));
  const hasFilters = used.length + query.where.length > 0;

  installClosing(ctx);

  return h('div', { class: 'filter-bar' },
    h('div', { class: 'popover-anchor' },
      h('button', {
        class: 'btn btn--sm', type: 'button', 'aria-expanded': String(builder.open), 'aria-haspopup': 'dialog', 'data-popover-toggle': true, 'data-focus-key': 'filter-toggle',
        onClick: () => ctx.set(() => { builder.open = !builder.open; })
      }, icon('plus'), 'Add filter'),
      builder.open ? menu(components, names, ctx) : null),
    hasFilters
      ? h('div', { class: 'chips' },
          used.map(({ mode, name }) => chip(mode, MODE_WORDS[mode], names.get(name) ?? shortName(name), `${mode}-${name}`, ctx,
            () => ctx.query(next => { next[mode] = next[mode].filter(candidate => candidate !== name); }))),
          query.where.map((filter, index) => chip('where', names.get(filter.component) ?? shortName(filter.component), describeWhere(filter), `where-${index}`, ctx,
            () => ctx.query(next => { next.where.splice(index, 1); }))),
          h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick: () => ctx.query(next => { next.with = []; next.any = []; next.without = []; next.where = []; }) }, 'Clear'))
      : h('span', { class: 'faint' }, 'Showing every entity'));
}

/**
 * Components that share a name in different namespaces are told apart by their full name.
 *
 * @param {{ name: string, fullName: string }[]} components The components of the world.
 * @returns {Map<string, string>} The label of every component by its full name.
 */
function nameLabels(components) {
  const counts = new Map();
  for (const component of components) {
    counts.set(component.name, (counts.get(component.name) ?? 0) + 1);
  }

  return new Map(components.map(component => [component.fullName, counts.get(component.name) > 1 ? component.fullName : component.name]));
}

/**
 * A filter in use, with a button that removes it.
 *
 * @param {string} mode The kind of filter, which colors the chip.
 * @param {string} word The word for the kind: 'has', 'without'.
 * @param {string} text What the filter says.
 * @param {string} key Keeps the focus on the button when the page is built again.
 * @param {object} ctx The context of the dashboard.
 * @param {() => void} remove Removes the filter.
 * @returns {HTMLElement} The chip.
 */
function chip(mode, word, text, key, ctx, remove) {
  return h('span', { class: 'chip', 'data-mode': mode },
    h('span', { class: 'chip-mode' }, word),
    text,
    h('button', { class: 'btn btn--quiet btn--icon', type: 'button', 'aria-label': `Remove the filter ${word} ${text}`, 'data-focus-key': `chip-${key}`, onClick: remove }, icon('x')));
}

// ---- The menu --------------------------------------------------------------------------------

/**
 * The menu that adds a filter, in the step the user is at: choosing a component, then for a filter on a value the field and the comparison.
 *
 * @param {object[]} components The components of the world.
 * @param {Map<string, string>} names The label of every component by its full name.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The menu.
 */
function menu(components, names, ctx) {
  const builder = ctx.ui.entities.builder;
  const choosingField = builder.kind === 'where' && builder.component;

  return h('div', {
    class: 'popover', role: 'dialog', 'aria-label': 'Add a filter',
    onKeydown: event => { if (event.key === 'Escape') { event.stopPropagation(); ctx.set(() => { builder.open = false; }); } }
  },
    segmented({
      label: 'Kind of filter',
      options: KINDS,
      value: builder.kind,
      onChange: kind => ctx.set(() => { Object.assign(builder, emptyBuilder(), { open: true, kind }); })
    }),
    choosingField ? valueStep(builder, names, ctx) : componentStep(components, names, ctx));
}

/**
 * The first step: a searchable list of components.
 *
 * @param {object[]} components The components of the world.
 * @param {Map<string, string>} names The label of every component by its full name.
 * @param {object} ctx The context of the dashboard.
 * @returns {Array} The search field and the list.
 */
function componentStep(components, names, ctx) {
  const builder = ctx.ui.entities.builder;
  const query = ctx.ui.entities.query;
  const found = filterCommands(components.map(component => ({ ...component, label: component.name })), builder.search);
  const shown = found.slice(0, MAX_LISTED);
  const isChosen = component => builder.kind !== 'where' && query[builder.kind].includes(component.fullName);

  return [
    h('input', {
      class: 'field popover-search', type: 'search', placeholder: 'Search components', 'aria-label': 'Search components', value: builder.search, autocomplete: 'off',
      'data-focus-key': 'picker-search',
      onInput: event => ctx.set(() => { builder.search = event.target.value; })
    }),
    h('ul', { class: 'picker', role: 'listbox', 'aria-label': 'Components' },
      shown.map(component => h('li', {},
        h('button', {
          class: 'picker-item', type: 'button', role: 'option', 'aria-selected': String(isChosen(component)), 'data-focus-key': `pick-${component.fullName}`,
          title: component.fullName,
          onClick: () => choose(component, ctx)
        },
          h('span', { class: 'picker-name' }, names.get(component.fullName)),
          isChosen(component) ? icon('check') : builder.kind === 'where' ? icon('chevron-right') : null))),
      shown.length === 0 ? h('li', { class: 'picker-empty' }, 'No component has this name.') : null,
      found.length > shown.length ? h('li', { class: 'picker-empty' }, `${found.length - shown.length} more, type to narrow down.`) : null)
  ];
}

/**
 * A component was chosen. A filter on a value goes on to choose a field, every other kind adds or removes the component.
 *
 * @param {object} component The component.
 * @param {object} ctx The context of the dashboard.
 */
function choose(component, ctx) {
  const builder = ctx.ui.entities.builder;
  if (builder.kind === 'where') {
    ctx.set(() => { Object.assign(builder, { component: component.fullName, field: null, op: '==', value: '', search: '' }); });
    ctx.refresh();
    return;
  }

  const kind = builder.kind;
  ctx.query(query => {
    const list = query[kind];
    const at = list.indexOf(component.fullName);
    if (at >= 0) {
      list.splice(at, 1);
    } else {
      list.push(component.fullName);
    }
  });
}

/**
 * The second step of a filter on a value: the field of the component, the comparison and the value.
 *
 * @param {object} builder What the user chose so far.
 * @param {Map<string, string>} names The label of every component by its full name.
 * @param {object} ctx The context of the dashboard.
 * @returns {Array} The elements of the step.
 */
function valueStep(builder, names, ctx) {
  const entry = ctx.store.fields.get(builder.component);
  const back = h('button', {
    class: 'btn btn--quiet btn--sm popover-back', type: 'button', 'data-focus-key': 'picker-back',
    onClick: () => ctx.set(() => { Object.assign(builder, { component: null, field: null, value: '', search: '' }); })
  }, icon('chevron-left'), names.get(builder.component) ?? shortName(builder.component));

  if (!entry || entry.status === 'loading') {
    return [back, h('p', { class: 'faint popover-note' }, 'Asking the game for the fields…')];
  }

  if (entry.status === 'error') {
    return [back, h('p', { class: 'popover-note', 'data-tone': 'danger' }, entry.message)];
  }

  if (entry.fields.length === 0) {
    return [back, h('p', { class: 'faint popover-note' }, 'This component has no number, boolean, enum or text to compare.')];
  }

  const field = entry.fields.find(candidate => candidate.path === builder.field);
  return [back, fieldList(entry.fields, builder, ctx), field ? valueForm(field, builder, ctx) : h('p', { class: 'faint popover-note' }, 'Pick the field to compare.')];
}

/**
 * The fields of the component that can be compared.
 *
 * @param {object[]} fields The fields as the server describes them.
 * @param {object} builder What the user chose so far.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The list.
 */
function fieldList(fields, builder, ctx) {
  return h('ul', { class: 'picker', role: 'listbox', 'aria-label': 'Fields' },
    fields.map(field => h('li', {},
      h('button', {
        class: 'picker-item', type: 'button', role: 'option', 'aria-selected': String(field.path === builder.field), 'data-focus-key': `field-${field.path}`,
        onClick: () => ctx.set(() => { Object.assign(builder, { field: field.path, op: operatorsFor(field.kind)[0], value: field.kind === 'Boolean' ? 'true' : '' }); })
      }, h('span', { class: 'picker-name mono' }, field.path), h('span', { class: 'faint mono' }, field.type)))));
}

/**
 * The comparison and the value of a filter, with the button that adds it.
 *
 * @param {object} field The chosen field.
 * @param {object} builder What the user chose so far.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The form.
 */
function valueForm(field, builder, ctx) {
  const add = () => {
    if (builder.value === '' && field.kind !== 'Text') {
      return;
    }

    const filter = { component: builder.component, path: field.path, op: builder.op, value: builder.value };
    ctx.query(query => { query.where.push(filter); });
    ctx.set(() => { Object.assign(builder, { field: null, value: '' }); });
  };

  const input = field.kind === 'Boolean'
    ? segmented({ label: 'Value', options: [{ value: 'true', label: 'true' }, { value: 'false', label: 'false' }], value: builder.value, onChange: value => ctx.set(() => { builder.value = value; }) })
    : h('input', {
        class: 'field', type: field.kind === 'Number' ? 'number' : 'text', step: 'any', value: builder.value, autocomplete: 'off', 'aria-label': `Value for ${field.path}`,
        placeholder: field.kind === 'Enum' ? 'Name of a member' : field.kind === 'Text' ? 'Text' : 'Number', 'data-focus-key': 'value-input',
        onInput: event => { builder.value = event.target.value; },
        onKeydown: event => { if (event.key === 'Enter') { add(); } }
      });

  return h('div', { class: 'value-form' },
    h('span', { class: 'mono value-field' }, field.path),
    segmented({ label: 'Comparison', options: operatorsFor(field.kind).map(op => ({ value: op, label: op })), value: builder.op, onChange: op => ctx.set(() => { builder.op = op; }) }),
    input,
    h('button', { class: 'btn btn--primary btn--sm', type: 'button', onClick: add }, icon('plus'), 'Add'));
}

/**
 * Closes the menu on a click elsewhere. The page is rebuilt all the time, so the check happens before the click reaches
 * the element: afterwards the element it hit might be gone already.
 */
function installClosing(ctx) {
  if (closingInstalled) {
    return;
  }

  closingInstalled = true;
  document.addEventListener('pointerdown', event => {
    const builder = ctx.ui.entities.builder;
    if (builder.open && !event.target.closest?.('.popover, [data-popover-toggle]')) {
      ctx.set(() => { builder.open = false; });
    }
  }, true);
}
