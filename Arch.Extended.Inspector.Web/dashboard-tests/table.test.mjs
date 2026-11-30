import assert from 'node:assert/strict';
import { test } from 'node:test';
import { nextSort, sortRows } from '../wwwroot/lib/table.js';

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
