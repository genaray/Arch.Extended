/** Tables: sortable columns, selectable rows, and the cell that shows a bar next to a number. Sorting is pure, the rest builds the page. */

import { h } from './dom.js';
import { icon } from './icons.js';
import { meter } from './charts.js';

/**
 * A table. A column is { key, title, numeric, value, render, hint, className }:
 * value makes the column sortable and is what it sorts by, render (default: value) creates the content of a cell, numeric aligns it right.
 * With onSelect, rows can be chosen by click, Enter or the arrow keys.
 *
 * @param {object} options
 * @param {string} options.label What the table shows, for screen readers.
 * @param {object[]} options.columns The columns.
 * @param {object[]} options.rows The rows.
 * @param {{ key: string, descending: boolean }} [options.sort] The sort that is applied. Without it the rows keep their order.
 * @param {(sort: object) => void} [options.onSort] Called when a column header is clicked, which makes the sortable headers buttons.
 * @param {(row: object) => string|null} [options.rowClass] The css class of a row.
 * @param {(row: object) => Node|null} [options.rowDetail] A node that is shown below its row.
 * @param {(row: object) => void} [options.onSelect] Called when a row is chosen.
 * @param {(row: object) => string} [options.rowKey] Tells rows apart, needed with onSelect.
 * @param {string} [options.selectedKey] The key of the selected row.
 * @returns {HTMLElement} The table.
 */
export function dataTable({ label, columns, rows, sort, onSort, rowClass, rowDetail, onSelect, rowKey, selectedKey }) {
  const ordered = sort ? sortRows(rows, sort, columns) : rows;

  const head = h('tr', {}, columns.map(column => headerCell(column, sort, onSort)));
  const body = ordered.flatMap(row => {
    const key = rowKey?.(row);
    const cells = h('tr', {
      class: rowClass?.(row),
      ...(onSelect ? selectableRow(row, key, selectedKey, rows, rowKey, onSelect) : {})
    }, columns.map(column =>
      h('td', { class: [column.numeric ? 'num' : '', column.className ?? ''].join(' ').trim() || null }, (column.render ?? column.value)(row))));
    const detail = rowDetail?.(row);

    return detail ? [cells, h('tr', { class: 'row-detail' }, h('td', { colspan: columns.length }, detail))] : [cells];
  });

  return h('div', { class: 'table-scroll' },
    h('table', { class: 'data-table', 'aria-label': label }, h('thead', {}, head), h('tbody', {}, body)));
}

/**
 * The attributes that make a row selectable by click and by keyboard: Enter and space choose it, the arrow keys move to the next row.
 *
 * @param {object} row The row.
 * @param {string} key The key of the row.
 * @param {string} selectedKey The key of the selected row.
 * @param {object[]} rows All rows, in the order shown, which the arrow keys walk through.
 * @param {(row: object) => string} rowKey Tells rows apart.
 * @param {(row: object) => void} onSelect Called when a row is chosen.
 * @returns {object} The attributes for h.
 */
function selectableRow(row, key, selectedKey, rows, rowKey, onSelect) {
  const move = (step, event) => {
    const next = rows[rows.findIndex(candidate => rowKey(candidate) === key) + step];
    if (next) {
      event.preventDefault();
      onSelect(next);
    }
  };

  return {
    'data-selectable': true,
    tabindex: 0,
    'aria-selected': String(key === selectedKey),
    'data-focus-key': `row-${key}`,
    onClick: () => onSelect(row),
    onKeydown: event => {
      if (event.key === 'Enter' || event.key === ' ') {
        event.preventDefault();
        onSelect(row);
      } else if (event.key === 'ArrowDown') {
        move(1, event);
      } else if (event.key === 'ArrowUp') {
        move(-1, event);
      }
    }
  };
}

/**
 * The header cell of a column. A sortable one is a button that says which way the table is sorted.
 *
 * @param {object} column The column.
 * @param {object} sort The current sort.
 * @param {(sort: object) => void} onSort Called when the header is clicked.
 * @returns {HTMLElement} The cell.
 */
function headerCell(column, sort, onSort) {
  const sortable = Boolean(column.value && onSort);
  const active = sortable && sort?.key === column.key;
  const ariaSort = active ? (sort.descending ? 'descending' : 'ascending') : sortable ? 'none' : null;

  return h('th', { scope: 'col', class: column.numeric ? 'num' : null, title: column.hint, 'aria-sort': ariaSort },
    sortable
      ? h('button', { class: 'sort-button', type: 'button', 'data-focus-key': `sort-${column.key}`, onClick: () => onSort(nextSort(sort, column.key)) },
          column.title, active ? icon(sort.descending ? 'arrow-down' : 'arrow-up') : null)
      : column.title);
}

/**
 * A bar and the number it stands for.
 *
 * @param {number} ratio The filled share from zero to one.
 * @param {string} label The number as text.
 * @param {string} [tone] The color of the bar, see meter.
 * @returns {HTMLElement} The cell content.
 */
export function meterCell(ratio, label, tone) {
  return h('div', { class: 'meter-row' }, meter(ratio, { tone }), h('span', { class: 'meter-label' }, label));
}

/**
 * Sorts rows by a column. Columns without a value function keep the order.
 *
 * @param {object[]} rows The rows.
 * @param {{ key: string, descending: boolean }|null} sort The chosen column, see nextSort.
 * @param {{ key: string, value?: (row: object) => (number|string) }[]} columns The columns of the table.
 * @returns {object[]} The rows in the new order, the same array if there is nothing to sort by.
 */
export function sortRows(rows, sort, columns) {
  const column = columns.find(candidate => candidate.key === sort?.key);
  if (!column?.value) {
    return rows;
  }

  const direction = sort.descending ? -1 : 1;
  return [...rows].sort((left, right) => compare(column.value(left), column.value(right)) * direction);
}

/**
 * Chooses a column. Choosing the same one again reverses the order, a new one starts with the largest values.
 *
 * @param {{ key: string, descending: boolean }} sort The current sort.
 * @param {string} key The column that was clicked.
 * @returns {{ key: string, descending: boolean }} The new sort.
 */
export function nextSort(sort, key) {
  return sort.key === key ? { key, descending: !sort.descending } : { key, descending: true };
}


/** Compares two values of a column: texts alphabetically, numbers by size. */
function compare(left, right) {
  return typeof left === 'string' ? left.localeCompare(right) : left - right;
}
