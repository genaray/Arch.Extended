import assert from 'node:assert/strict';
import { test } from 'node:test';
import { nextSort, sortRows, timingIndex, walk } from '../wwwroot/lib/model.js';

const node = (name, children = []) => ({ name, children });

test('walk visits parents before their children and tells the depth', () => {
  const tree = [node('Root', [node('A', [node('A1')]), node('B')])];

  assert.deepEqual([...walk(tree)].map(({ node: item, depth }) => `${depth}:${item.name}`), ['0:Root', '1:A', '2:A1', '1:B']);
});

test('timingIndex finds timings by name and phase', () => {
  const state = { systems: { timings: [{ name: 'Move', phase: 'Update', meanMs: 1 }, { name: 'Move', phase: 'AfterUpdate', meanMs: 2 }] } };

  const index = timingIndex(state);

  assert.equal(index.get('Move|Update').meanMs, 1);
  assert.equal(index.get('Move|AfterUpdate').meanMs, 2);
  assert.equal(index.get('Move|BeforeUpdate'), undefined);
});

const columns = [{ key: 'name', value: row => row.name }, { key: 'size', value: row => row.size }, { key: 'plain' }];
const rows = [{ name: 'b', size: 2 }, { name: 'a', size: 3 }, { name: 'c', size: 1 }];

test('sortRows sorts numbers and text in both directions without touching the input', () => {
  assert.deepEqual(sortRows(rows, { key: 'size', descending: true }, columns).map(row => row.size), [3, 2, 1]);
  assert.deepEqual(sortRows(rows, { key: 'size', descending: false }, columns).map(row => row.size), [1, 2, 3]);
  assert.deepEqual(sortRows(rows, { key: 'name', descending: false }, columns).map(row => row.name), ['a', 'b', 'c']);
  assert.deepEqual(rows.map(row => row.name), ['b', 'a', 'c']);
});

test('sortRows keeps the order for a column that can not be sorted', () => {
  assert.equal(sortRows(rows, { key: 'plain', descending: true }, columns), rows);
  assert.equal(sortRows(rows, { key: 'missing', descending: true }, columns), rows);
  assert.equal(sortRows(rows, undefined, columns), rows);
});

test('nextSort reverses the same column and starts a new one with the largest values', () => {
  assert.deepEqual(nextSort({ key: 'size', descending: true }, 'size'), { key: 'size', descending: false });
  assert.deepEqual(nextSort({ key: 'size', descending: false }, 'size'), { key: 'size', descending: true });
  assert.deepEqual(nextSort({ key: 'size', descending: false }, 'name'), { key: 'name', descending: true });
});

test('walk tells the parent of every node, a root has none', () => {
  const tree = [node('Root', [node('A', [node('A1')]), node('B')])];
  const parents = Object.fromEntries([...walk(tree)].map(({ node: item, parent }) => [item.name, parent?.name ?? null]));

  assert.deepEqual(parents, { Root: null, A: 'Root', A1: 'A', B: 'Root' });
});
