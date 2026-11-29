import assert from 'node:assert/strict';
import { test } from 'node:test';
import { buildGraph, chunkCells, intensity, layoutGraph, neighbours } from '../wwwroot/lib/archetype-graph.js';

const archetype = (components, entities) => ({ label: components.join(' + '), components, componentTypes: components.map(name => `Game.${name}`), entities });

const archetypes = [
  archetype(['Position'], 10),
  archetype(['Position', 'Velocity'], 500),
  archetype(['Position', 'Velocity', 'Sprite'], 90),
  archetype(['Position', 'Sprite'], 4),
  archetype(['Health'], 1)
];

const SIZES = { nodeWidth: 100, nodeHeight: 20, columnGap: 50, rowGap: 10 };
const idOf = (graph, label) => graph.nodes.find(node => node.label === label).id;

test('nodes are ordered by their entities and know their level', () => {
  const graph = buildGraph(archetypes);

  assert.deepEqual(graph.nodes.map(node => node.entities), [500, 90, 10, 4, 1]);
  assert.deepEqual(graph.nodes.map(node => node.level), [2, 3, 1, 2, 1]);
  assert.equal(graph.hidden, 0);
});

test('two archetypes are connected if one has one component more, and the edge names it', () => {
  const graph = buildGraph(archetypes);
  const edge = (from, to) => graph.edges.find(candidate => candidate.from === idOf(graph, from) && candidate.to === idOf(graph, to));

  assert.equal(edge('Position', 'Position + Velocity').component, 'Velocity');
  assert.equal(edge('Position', 'Position + Sprite').component, 'Sprite');
  assert.equal(edge('Position + Velocity', 'Position + Velocity + Sprite').component, 'Sprite');
  assert.equal(edge('Position + Sprite', 'Position + Velocity + Sprite').component, 'Velocity');
  assert.equal(graph.edges.length, 4);
});

test('archetypes that share no components, or differ by more than one, are not connected', () => {
  const graph = buildGraph(archetypes);
  const health = idOf(graph, 'Health');

  assert.ok(graph.edges.every(edge => edge.from !== health && edge.to !== health));
  assert.ok(!graph.edges.some(edge => edge.from === idOf(graph, 'Position') && edge.to === idOf(graph, 'Position + Velocity + Sprite')));
});

test('a larger archetype that does not contain the smaller one is not connected to it', () => {
  const graph = buildGraph([archetype(['A', 'B'], 1), archetype(['A', 'C', 'D'], 1)]);

  assert.deepEqual(graph.edges, []);
});

test('only the archetypes with most entities are included, and the rest is counted', () => {
  const graph = buildGraph(archetypes, 3);

  assert.deepEqual(graph.nodes.map(node => node.entities), [500, 90, 10]);
  assert.equal(graph.hidden, 2);
  assert.ok(graph.edges.every(edge => edge.from < 3 && edge.to < 3));
});

test('layout gives every level a column, from the fewest components to the most', () => {
  const graph = buildGraph(archetypes);
  const { positions, width } = layoutGraph(graph, SIZES);
  const xOf = label => positions.get(idOf(graph, label)).x;

  assert.equal(xOf('Position'), 0);
  assert.equal(xOf('Health'), 0);
  assert.equal(xOf('Position + Velocity'), 150);
  assert.equal(xOf('Position + Velocity + Sprite'), 300);
  assert.equal(width, 3 * 100 + 2 * 50);
});

test('layout places nodes in a column below each other without overlap', () => {
  const graph = buildGraph(archetypes);
  const { positions, height } = layoutGraph(graph, SIZES);
  const column = graph.nodes.filter(node => node.level === 2).map(node => positions.get(node.id).y).sort((left, right) => left - right);

  assert.equal(column.length, 2);
  assert.ok(column[1] - column[0] >= SIZES.nodeHeight + SIZES.rowGap);
  assert.ok(Math.max(...[...positions.values()].map(position => position.y + SIZES.nodeHeight)) <= height);
});

test('layout puts a node next to the neighbours it comes from', () => {
  const sources = [archetype(['A'], 9), archetype(['B'], 8), archetype(['A', 'X'], 1), archetype(['B', 'Y'], 100)];
  const graph = buildGraph(sources);
  const { positions } = layoutGraph(graph, SIZES);
  const yOf = label => positions.get(idOf(graph, label)).y;

  assert.ok(yOf('A + X') < yOf('B + Y') === yOf('A') < yOf('B'), 'the order follows the sources, so no connection crosses another');
});

test('layout of an empty graph does not fail', () => {
  const layout = layoutGraph(buildGraph([]), SIZES);

  assert.equal(layout.positions.size, 0);
  assert.ok(layout.width > 0 && layout.height > 0);
});

test('neighbours are the archetypes an archetype can come from and go to, and itself', () => {
  const graph = buildGraph(archetypes);
  const linked = neighbours(graph, idOf(graph, 'Position + Velocity'));

  assert.deepEqual([...linked].sort(), ['Position', 'Position + Velocity', 'Position + Velocity + Sprite'].map(label => idOf(graph, label)).sort());
  assert.deepEqual([...neighbours(graph, idOf(graph, 'Health'))], [idOf(graph, 'Health')]);
});

test('intensity grows with the amount of entities on a logarithmic scale', () => {
  assert.equal(intensity(0, 1000), 0);
  assert.equal(intensity(1000, 1000), 1);
  assert.ok(intensity(10, 1000) > 0.3 && intensity(10, 1000) < 0.4, 'ten of a thousand is about a third');
  assert.equal(intensity(5, 0), 0);
});

test('chunkCells makes a cell of every chunk and tells how full it is', () => {
  const cells = chunkCells([100, 100, 25], 100, 50);

  assert.deepEqual(cells, [
    { first: 0, last: 0, fill: 1, entities: 100 },
    { first: 1, last: 1, fill: 1, entities: 100 },
    { first: 2, last: 2, fill: 0.25, entities: 25 }
  ]);
});

test('chunkCells shares cells between chunks if there are too many, and averages their fill', () => {
  const cells = chunkCells([100, 100, 100, 100, 50], 100, 2);

  assert.equal(cells.length, 2);
  assert.deepEqual([cells[0].first, cells[0].last, cells[0].fill], [0, 2, 1]);
  assert.deepEqual([cells[1].first, cells[1].last, cells[1].fill], [3, 4, 0.75]);
  assert.equal(cells.reduce((sum, cell) => sum + cell.entities, 0), 450);
});

test('chunkCells of nothing is nothing', () => {
  assert.deepEqual(chunkCells([], 100, 10), []);
  assert.deepEqual(chunkCells([5], 0, 10), []);
});
