import assert from 'node:assert/strict';
import { test } from 'node:test';
import { formatValue, summarize, unitName } from '../wwwroot/lib/units.js';

test('unitName says units the way people do', () => {
  assert.equal(unitName('By'), 'bytes');
  assert.equal(unitName('s'), 'seconds');
  assert.equal(unitName('1'), 'ratio');
  assert.equal(unitName('{entity}'), 'count');
  assert.equal(unitName('{change}/s'), 'count per second');
  assert.equal(unitName(''), '');
  assert.equal(unitName(undefined), '');
});

test('formatValue follows the unit', () => {
  assert.equal(formatValue('By', 2048), '2.0 KiB');
  assert.equal(formatValue('s', 0.0125), '12.5 ms');
  assert.equal(formatValue('1', 0.5), '0.50');
  assert.equal(formatValue('{entity}', 1234), '1,234');
  assert.equal(formatValue('{change}/s', 25), '25/s');
  assert.equal(formatValue('{change}/s', 2.5), '2.50/s');
});

test('summarize describes one series by its value and several by their number', () => {
  assert.equal(summarize({ type: 'gauge', unit: 'By', series: [{ labels: {}, value: 1024 }] }), '1.0 KiB');
  assert.equal(summarize({ type: 'gauge', unit: '{entity}', series: [{ value: 1 }, { value: 2 }] }), '2 series');
  assert.equal(summarize({ type: 'gauge', unit: '', series: [] }), '');
});

test('summarize shows the average of a histogram', () => {
  const metric = { type: 'histogram', unit: 's', series: [{ count: 2, sum: 0.004 }, { count: 2, sum: 0.008 }] };

  assert.equal(summarize(metric), '4 values, 3.00 ms on average');
  assert.equal(summarize({ type: 'histogram', unit: 's', series: [{ count: 0, sum: 0 }] }), '0 values, 0 ms on average');
});
