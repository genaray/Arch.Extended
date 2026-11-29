/**
 * The archetypes of a world as a graph: an entity moves from one archetype to another when a component is added or removed,
 * so two archetypes are connected if one has exactly one component more than the other. Pure functions, nothing here touches the page.
 */

/** How many archetypes the graph shows at most, more would be unreadable. */
export const DEFAULT_MAX_NODES = 40;

/**
 * The graph of the archetypes. A node is { id, label, level, entities, components, componentTypes }, level is the number of components.
 * An edge is { from, to, component }, it leads from the archetype without the component to the one with it.
 * Only the archetypes with the most entities are included.
 *
 * @param {object[]} archetypes The archetypes of the world.
 * @param {number} [maxNodes] How many archetypes to include at most.
 * @returns {{ nodes: object[], edges: object[], hidden: number }} The graph, hidden is how many archetypes were left out.
 */
export function buildGraph(archetypes, maxNodes = DEFAULT_MAX_NODES) {
  const nodes = [...archetypes]
    .sort((left, right) => right.entities - left.entities)
    .slice(0, maxNodes)
    .map((archetype, id) => ({
      id,
      label: archetype.label,
      level: archetype.components.length,
      entities: archetype.entities,
      components: new Set(archetype.components),
      componentTypes: archetype.componentTypes
    }));

  return { nodes, edges: connect(nodes), hidden: Math.max(0, archetypes.length - nodes.length) };
}

/**
 * The edges between all nodes, of which the larger one has one component more.
 *
 * @param {object[]} nodes The nodes of the graph.
 * @returns {object[]} The edges.
 */
function connect(nodes) {
  const edges = [];
  for (const smaller of nodes) {
    for (const larger of nodes) {
      const added = larger.level === smaller.level + 1 ? addedComponent(smaller, larger) : null;
      if (added !== null) {
        edges.push({ from: smaller.id, to: larger.id, component: added });
      }
    }
  }

  return edges;
}

/**
 * The one component the larger archetype has more, or null if it is not the smaller one plus a component.
 *
 * @param {{ components: Set<string> }} smaller The archetype with fewer components.
 * @param {{ components: Set<string> }} larger The archetype with one component more.
 * @returns {string|null} The component.
 */
function addedComponent(smaller, larger) {
  let added = null;
  for (const component of larger.components) {
    if (!smaller.components.has(component)) {
      added = component;
    }
  }

  return [...smaller.components].every(component => larger.components.has(component)) ? added : null;
}

/**
 * Where the nodes go: a column for every number of components, the one with the fewest on the left. Inside a column the nodes are
 * ordered by where their neighbours in the column before are, which keeps the connections from crossing more than they have to.
 *
 * @param {{ nodes: object[], edges: object[] }} graph The graph.
 * @param {{ nodeWidth: number, nodeHeight: number, columnGap: number, rowGap: number }} sizes The size of a node and the space between them.
 * @returns {{ positions: Map<number, { x: number, y: number }>, width: number, height: number }} The top left corner of every node by its id, and the size of the whole picture.
 */
export function layoutGraph(graph, { nodeWidth, nodeHeight, columnGap, rowGap }) {
  const levels = [...new Set(graph.nodes.map(node => node.level))].sort((left, right) => left - right);
  const columns = levels.map(level => graph.nodes.filter(node => node.level === level));
  const rowOf = new Map();

  columns.forEach((column, index) => {
    if (index > 0) {
      column.sort((left, right) => barycenter(left, graph, rowOf) - barycenter(right, graph, rowOf));
    }

    column.forEach((node, row) => rowOf.set(node.id, row));
  });

  const rows = Math.max(1, ...columns.map(column => column.length));
  const height = rows * nodeHeight + (rows - 1) * rowGap;
  const positions = new Map();

  columns.forEach((column, index) => {
    const offset = (height - (column.length * nodeHeight + (column.length - 1) * rowGap)) / 2;
    column.forEach((node, row) => {
      positions.set(node.id, { x: index * (nodeWidth + columnGap), y: offset + row * (nodeHeight + rowGap) });
    });
  });

  return { positions, width: Math.max(1, columns.length) * nodeWidth + Math.max(0, columns.length - 1) * columnGap, height };
}

/**
 * The average row of the neighbours that were placed already. A node without any keeps the order it has, behind the others.
 *
 * @param {{ id: number }} node The node.
 * @param {{ edges: object[] }} graph The graph.
 * @param {Map<number, number>} rowOf The row of every node that was placed.
 * @returns {number} The average row.
 */
function barycenter(node, graph, rowOf) {
  const rows = graph.edges
    .filter(edge => edge.to === node.id && rowOf.has(edge.from))
    .map(edge => rowOf.get(edge.from));

  return rows.length === 0 ? Number.MAX_SAFE_INTEGER : rows.reduce((sum, row) => sum + row, 0) / rows.length;
}

/**
 * How strongly a node is drawn. The amounts of entities differ by orders of magnitude, so the scale is logarithmic.
 *
 * @param {number} entities The entities of the node.
 * @param {number} mostEntities The entities of the largest node.
 * @returns {number} The strength from 0 to 1.
 */
export function intensity(entities, mostEntities) {
  return mostEntities <= 0 ? 0 : Math.log1p(entities) / Math.log1p(mostEntities);
}

/**
 * The archetypes an archetype is connected to, in both directions: where an entity can go from it, and where it can come from.
 *
 * @param {{ edges: object[] }} graph The graph.
 * @param {number} id The id of the node.
 * @returns {Set<number>} The ids of the node and its neighbours.
 */
export function neighbours(graph, id) {
  const linked = new Set([id]);
  for (const edge of graph.edges) {
    if (edge.from === id) {
      linked.add(edge.to);
    } else if (edge.to === id) {
      linked.add(edge.from);
    }
  }

  return linked;
}

// ---- Chunks ---------------------------------------------------------------------------------

/**
 * The chunks of an archetype as cells for a picture. More chunks than maxCells share cells, a cell then shows the average of its chunks.
 *
 * @param {number[]} chunkEntities How many entities each chunk holds.
 * @param {number} capacity How many entities fit into a chunk.
 * @param {number} maxCells The most cells to return.
 * @returns {{ first: number, last: number, fill: number, entities: number }[]} The cells, fill is from 0 to 1.
 */
export function chunkCells(chunkEntities, capacity, maxCells) {
  if (chunkEntities.length === 0 || capacity <= 0) {
    return [];
  }

  const per = Math.ceil(chunkEntities.length / maxCells);
  const cells = [];

  for (let first = 0; first < chunkEntities.length; first += per) {
    const last = Math.min(first + per, chunkEntities.length) - 1;
    const entities = chunkEntities.slice(first, last + 1).reduce((sum, count) => sum + count, 0);
    cells.push({ first, last, fill: entities / (capacity * (last - first + 1)), entities });
  }

  return cells;
}
