/** The archetypes as a graph, and their chunks as rows of squares. */

import { h, svg } from '../lib/dom.js';
import { buildGraph, chunkCells, intensity, layoutGraph, neighbours } from '../lib/archetype-graph.js';
import { clipEnd, number, percent, plural } from '../lib/format.js';
import { emptyState } from '../lib/components.js';

const NODE_HEIGHT = 36;
const COLUMN_GAP = 96;
const ROW_GAP = 12;
const GRAPH_PADDING = 8;
const LABEL_LENGTH = 44;
const CHARACTER_WIDTH = 7;
const COUNT_WIDTH = 64;
const MAX_CHUNK_CELLS = 400;

// Where the pointer is. The page is built again every time the game reports, so what is highlighted has to outlive the elements.
let focused = null;

// ---- The graph --------------------------------------------------------------------------------

/**
 * The body of the graph tab: archetypes as boxes, connected where one component more turns one into the other.
 *
 * @param {object} world The world of the state.
 * @param {object} ctx The context of the dashboard.
 * @returns {Array|HTMLElement} The picture and a note about what was left out, or a message if the world is empty.
 */
export function graphBody(world, ctx) {
  const graph = buildGraph(world.archetypeList);

  return graph.nodes.length === 0
    ? emptyState('The world holds no entities yet.', 'layers')
    : [graphPicture(graph, world, ctx), graph.hidden > 0 ? h('p', { class: 'faint graph-note' }, `The ${graph.nodes.length} archetypes with the most entities are shown, ${plural(graph.hidden, 'smaller one')} left out.`) : null];
}

/** A node is as wide as the longest name needs, so every name can be read in full. */
function sizeOf(graph) {
  const longest = Math.min(LABEL_LENGTH, Math.max(...graph.nodes.map(node => node.label.length)));
  return { nodeWidth: Math.ceil(longest * CHARACTER_WIDTH + COUNT_WIDTH), nodeHeight: NODE_HEIGHT, columnGap: COLUMN_GAP, rowGap: ROW_GAP };
}

/**
 * The picture of the graph. What is highlighted while the pointer is over a node is kept at module level, because the page is built again all the time.
 *
 * @param {object} graph The graph, see buildGraph.
 * @param {object} world The world of the state.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The picture.
 */
function graphPicture(graph, world, ctx) {
  const size = sizeOf(graph);
  const layout = layoutGraph(graph, size);
  const width = layout.width + 2 * GRAPH_PADDING;
  const height = layout.height + 2 * GRAPH_PADDING;
  const most = Math.max(...graph.nodes.map(node => node.entities));
  const active = new Set(world.churn.filter(item => item.perSecond > 0).map(item => item.label));

  const edges = graph.edges.map(edge => edgeShape(edge, layout.positions, size));
  const nodes = graph.nodes.map(node => nodeShape(node, layout.positions.get(node.id), size, intensity(node.entities, most), active.has(node.label), ctx));
  const picture = svg('svg', {
    class: 'graph',
    width,
    height,
    viewBox: `${-GRAPH_PADDING} ${-GRAPH_PADDING} ${width} ${height}`,
    role: 'group',
    'aria-label': `${plural(graph.nodes.length, 'archetype')} and how entities move between them. The same numbers are in the table below.`
  }, edges, nodes);

  const show = id => {
    focused = id;
    highlight(picture, graph);
  };

  for (const element of picture.querySelectorAll('.graph-node')) {
    const id = Number(element.dataset.id);
    element.addEventListener('pointerenter', () => show(id));
    element.addEventListener('pointerleave', () => show(null));
    element.addEventListener('focus', () => show(id));
    element.addEventListener('blur', () => show(null));
  }

  highlight(picture, graph);
  return h('div', { class: 'graph-frame' }, picture);
}

/**
 * A connection between two archetypes, as a curve with the component that is added along it.
 *
 * @param {object} edge The edge of the graph.
 * @param {Map<number, object>} positions Where the nodes are.
 * @param {{ nodeWidth: number, nodeHeight: number }} size The size of a node.
 * @returns {SVGElement} The connection.
 */
function edgeShape(edge, positions, size) {
  const from = positions.get(edge.from);
  const to = positions.get(edge.to);
  const startX = from.x + size.nodeWidth;
  const startY = from.y + size.nodeHeight / 2;
  const endX = to.x;
  const endY = to.y + size.nodeHeight / 2;
  const bend = (endX - startX) / 2;

  return svg('g', { class: 'graph-edge', 'data-from': edge.from, 'data-to': edge.to },
    svg('title', {}, `Adding ${edge.component}`),
    svg('path', { d: `M${startX},${startY} C${startX + bend},${startY} ${endX - bend},${endY} ${endX},${endY}` }),
    svg('text', { x: (startX + endX) / 2, y: (startY + endY) / 2 - 5, 'text-anchor': 'middle' }, `+ ${edge.component}`));
}

/**
 * An archetype as a box with its name and entity count. A click shows its entities.
 *
 * @param {object} node The node of the graph.
 * @param {{ x: number, y: number }} position The top left corner.
 * @param {{ nodeWidth: number, nodeHeight: number }} size The size of a node.
 * @param {number} strength How many entities the node has compared to the largest one, from 0 to 1.
 * @param {boolean} isActive Whether entities moved in or out of the archetype lately.
 * @param {object} ctx The context of the dashboard.
 * @returns {SVGElement} The box.
 */
function nodeShape(node, position, size, strength, isActive, ctx) {
  return svg('g', {
    class: isActive ? 'graph-node is-active' : 'graph-node',
    'data-id': node.id,
    transform: `translate(${position.x},${position.y})`,
    tabindex: 0,
    role: 'button',
    'aria-label': `${node.label}, ${plural(node.entities, 'entity', 'entities')}. Show the entities.`,
    onClick: () => ctx.showEntities(node.componentTypes),
    onKeydown: event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); ctx.showEntities(node.componentTypes); } }
  },
  svg('title', {}, `${node.label}\n${plural(node.entities, 'entity', 'entities')}`),
  svg('rect', { class: 'graph-node-box', width: size.nodeWidth, height: size.nodeHeight, rx: 8 }),
  svg('rect', { class: 'graph-node-heat', width: size.nodeWidth, height: size.nodeHeight, rx: 8, style: { opacity: (0.08 + 0.42 * strength).toFixed(2) } }),
  svg('text', { class: 'graph-node-label', x: 12, y: size.nodeHeight / 2 }, clipEnd(node.label, LABEL_LENGTH)),
  svg('text', { class: 'graph-node-count', x: size.nodeWidth - 12, y: size.nodeHeight / 2, 'text-anchor': 'end' }, number(node.entities)));
}

/** Dims everything that has nothing to do with the node under the pointer, and shows what the connections add. */
function highlight(picture, graph) {
  const linked = focused === null ? null : neighbours(graph, focused);

  for (const node of picture.querySelectorAll('.graph-node')) {
    const id = Number(node.dataset.id);
    node.classList.toggle('is-dim', linked !== null && !linked.has(id));
    node.classList.toggle('is-focused', id === focused);
  }

  for (const edge of picture.querySelectorAll('.graph-edge')) {
    const connected = focused !== null && (Number(edge.dataset.from) === focused || Number(edge.dataset.to) === focused);
    edge.classList.toggle('is-linked', connected);
    edge.classList.toggle('is-dim', focused !== null && !connected);
  }
}

// ---- The chunks -------------------------------------------------------------------------------

/**
 * The body of the chunks tab: one row of squares for each archetype, a square is a chunk and the fuller it is, the brighter.
 *
 * @param {object} world The world of the state.
 * @returns {HTMLElement} The rows or a message if there are no chunks.
 */
export function chunkBody(world) {
  const archetypes = [...world.archetypeList].filter(archetype => archetype.chunks > 0).sort((left, right) => right.chunks - left.chunks || right.entities - left.entities);

  return archetypes.length === 0
    ? emptyState('The world holds no chunks yet.', 'layers')
    : h('div', { class: 'chunk-rows' }, archetypes.map(chunkRow));
}

/**
 * One archetype with its chunks as squares.
 *
 * @param {object} archetype The archetype as the server describes it.
 * @returns {HTMLElement} The row.
 */
function chunkRow(archetype) {
  const cells = chunkCells(archetype.chunkEntities, archetype.entitiesPerChunk, MAX_CHUNK_CELLS);
  const unused = archetype.capacity - archetype.entities;
  const shared = archetype.chunkEntities.length < archetype.chunks || cells.length < archetype.chunkEntities.length;

  return h('div', { class: 'chunk-row' },
    h('div', { class: 'chunk-row-head' },
      h('span', { class: 'cell-name' }, archetype.label),
      h('span', { class: 'faint' }, `${plural(archetype.chunks, 'chunk')} of ${number(archetype.entitiesPerChunk)} · ${percent(archetype.fillRatio)} full · ${number(unused)} free`)),
    h('div', { class: 'chunk-cells', role: 'img', 'aria-label': `${archetype.label}: ${plural(archetype.chunks, 'chunk')}, ${percent(archetype.fillRatio)} full` },
      cells.map(cell => h('span', { class: 'chunk-cell', style: { '--fill': cell.fill.toFixed(3) }, title: cellTitle(cell, archetype) }))),
    shared ? h('p', { class: 'faint chunk-note' }, 'Chunks that do not fit are shown together, a square is then their average.') : null);
}

/**
 * The text that tells what a square stands for.
 *
 * @param {{ first: number, last: number, fill: number, entities: number }} cell The square.
 * @param {object} archetype The archetype it belongs to.
 * @returns {string} The text.
 */
function cellTitle(cell, archetype) {
  const chunks = cell.first === cell.last ? `Chunk ${cell.first + 1}` : `Chunks ${cell.first + 1} to ${cell.last + 1}`;
  return `${chunks}: ${number(cell.entities)} entities, ${percent(cell.fill)} full of ${number(archetype.entitiesPerChunk)} per chunk`;
}
