import assert from 'node:assert/strict';
import { test } from 'node:test';
import { cacheLineMarks, describeLayout, fieldRows, layoutParts, rulerTicks } from '../wwwroot/lib/component-layout.js';

const field = (name, offset, size, extra = {}) => ({ name, type: 'int', offset, size, isReference: false, inner: null, ...extra });
const layout = (size, fields, extra = {}) => ({ size, fields, gaps: [], paddingBytes: 0, fitsCacheLines: false, elementsPerCacheLine: 0, ...extra });

test('layoutParts covers the struct from the first byte to the last, fields and gaps', () => {
  const parts = layoutParts(layout(24, [field('First', 0, 1), field('Second', 8, 8), field('Third', 16, 1)]));

  assert.deepEqual(parts.map(part => [part.kind, part.offset, part.size, part.name ?? null]), [
    ['field', 0, 1, 'First'], ['gap', 1, 7, null], ['field', 8, 8, 'Second'], ['field', 16, 1, 'Third'], ['gap', 17, 7, null]
  ]);
  assert.equal(parts.reduce((sum, part) => sum + part.size, 0), 24);
});

test('layoutParts orders the fields by where they lie, not by how they were told', () => {
  const parts = layoutParts(layout(12, [field('Count', 8, 4), field('Owner', 0, 8, { isReference: true })]));

  assert.deepEqual(parts.map(part => part.name), ['Owner', 'Count']);
  assert.equal(parts[0].isReference, true);
});

test('layoutParts gives a field that overlaps an earlier one only the bytes that are new', () => {
  const parts = layoutParts(layout(16, [field('Whole', 0, 4), field('Same', 0, 4), field('Far', 8, 8)]));

  assert.deepEqual(parts.map(part => [part.kind, part.offset, part.size]), [['field', 0, 4], ['gap', 4, 4], ['field', 8, 8]]);
});

test('layoutParts of a struct without fields is a single gap that is as long as the struct', () => {
  assert.deepEqual(layoutParts(layout(1, [])).map(part => [part.kind, part.size]), [['gap', 1]]);
  assert.deepEqual(layoutParts(layout(0, [])), []);
});

test('layoutParts knows which fields are structs of their own', () => {
  const parts = layoutParts(layout(8, [field('Where', 0, 8, { inner: layout(8, []) })]));

  assert.equal(parts[0].isStruct, true);
});

test('cacheLineMarks lists the borders of cache lines inside a large struct', () => {
  assert.deepEqual(cacheLineMarks(64), []);
  assert.deepEqual(cacheLineMarks(65), [64]);
  assert.deepEqual(cacheLineMarks(200), [64, 128, 192]);
  assert.deepEqual(cacheLineMarks(8), []);
});

test('rulerTicks are round and not too many', () => {
  assert.deepEqual(rulerTicks(8), [0, 4, 8]);
  assert.deepEqual(rulerTicks(24), [0, 4, 8, 12, 16, 20, 24]);
  assert.ok(rulerTicks(72).length <= 17);
  assert.ok(rulerTicks(1000).length <= 17);
  assert.equal(rulerTicks(72).at(-1), 72, 'the end of the struct is marked');
});

test('fieldRows lists the fields in memory order, with the fields of a struct below it', () => {
  const inner = layout(8, [field('X', 0, 4), field('Y', 4, 4)]);
  const rows = fieldRows(layout(12, [field('Where', 4, 8, { type: 'Position', inner }), field('Flag', 0, 1)]));

  assert.deepEqual(rows.map(row => [row.depth, row.name, row.offset, row.isStruct]), [[0, 'Flag', 0, false], [0, 'Where', 4, true], [1, 'X', 0, false], [1, 'Y', 4, false]]);
});

test('describeLayout says how much is unused, in the order of the warning first', () => {
  const statements = describeLayout(layout(24, [field('A', 0, 1)], { paddingBytes: 14 }));

  assert.equal(statements[0].tone, 'warn');
  assert.equal(statements[0].text, '14 of 24 bytes are unused (58%). The processor reads them with the rest.');
});

test('describeLayout says so when every byte is used, and how many elements fill a cache line', () => {
  const statements = describeLayout(layout(8, [field('X', 0, 4), field('Y', 4, 4)], { fitsCacheLines: true, elementsPerCacheLine: 8 }));

  assert.deepEqual(statements.map(statement => statement.text), ['Every byte is used.', '8 elements fill a cache line exactly, none of them straddles two.']);
  assert.ok(statements.every(statement => statement.tone === 'ok'));
});

test('describeLayout warns about elements that straddle two cache lines, and about large ones', () => {
  assert.ok(describeLayout(layout(24, [field('A', 0, 8)], { elementsPerCacheLine: 2 })).at(-1).text.includes('some straddle two'));
  assert.equal(describeLayout(layout(130, [field('A', 0, 8)])).at(-1).text, 'One element spans 3 cache lines.');
});

test('describeLayout names a component without data', () => {
  assert.equal(describeLayout(layout(0, [])).at(-1).text, 'Holds no data, it only marks an entity.');
});

test('describeLayout tells about references, also those inside of structs', () => {
  const plain = describeLayout(layout(16, [field('Owner', 0, 8, { isReference: true })]));
  const nested = describeLayout(layout(16, [field('Inner', 0, 16, { inner: layout(16, [field('Owner', 0, 8, { isReference: true })]) })]));

  assert.ok(plain.some(statement => statement.text.includes('garbage collector')));
  assert.ok(nested.some(statement => statement.text.includes('garbage collector')));
  assert.ok(!describeLayout(layout(8, [field('X', 0, 8)])).some(statement => statement.text.includes('garbage collector')));
});
