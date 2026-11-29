/** Questions the views ask of a state, and the sorting of tables. Pure functions, nothing here touches the page. */

/** The phases of a system that are measured, in the order they run. */
export const PHASES = ['BeforeUpdate', 'Update', 'AfterUpdate'];

/**
 * Finds timings by system name and phase.
 *
 * @param {object} state The state of the server.
 * @returns {Map<string, object>} The timings by 'name|phase'.
 */
export function timingIndex(state) {
  const index = new Map();
  for (const timing of state.systems.timings) {
    index.set(`${timing.name}|${timing.phase}`, timing);
  }

  return index;
}

/**
 * Walks a tree of systems, parents before their children.
 *
 * @param {object[]} nodes The systems of a group, or the root groups.
 * @param {number} [depth=0] The depth of these nodes. Only the recursion needs it.
 * @param {object|null} [parent=null] The group these nodes belong to. Only the recursion needs it.
 * @yields {{ node: object, depth: number, parent: object|null }} Every system and group, the parent of a root is null.
 */
export function* walk(nodes, depth = 0, parent = null) {
  for (const node of nodes) {
    yield { node, depth, parent };
    yield* walk(node.children, depth + 1, node);
  }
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

/**
 * Adds a value to a set, or removes it if it is in there already. Used for what the user opens and closes.
 *
 * @param {Set} set The set to change.
 * @param {*} value The value to toggle.
 */
export function toggleMember(set, value) {
  if (!set.delete(value)) {
    set.add(value);
  }
}

/** Compares two values of a column: texts alphabetically, numbers by size. */
function compare(left, right) {
  return typeof left === 'string' ? left.localeCompare(right) : left - right;
}
