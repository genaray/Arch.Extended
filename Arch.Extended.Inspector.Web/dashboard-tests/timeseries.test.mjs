import assert from 'node:assert/strict';
import { test } from 'node:test';
import { clock, highest, nearestIndex, niceTicks, stack, timeTickIndexes } from '../wwwroot/lib/timeseries.js';

test('niceTicks uses round numbers and reaches the maximum', () => {
  assert.deepEqual(niceTicks(17).ticks, [0, 5, 10, 15, 20]);
  assert.equal(niceTicks(17).top, 20);
  assert.deepEqual(niceTicks(1).ticks, [0, 0.25, 0.5, 0.75, 1]);
  assert.deepEqual(niceTicks(100).ticks, [0, 25, 50, 75, 100]);
  assert.deepEqual(niceTicks(3).ticks, [0, 1, 2, 3]);
});

test('niceTicks always covers the maximum', () => {
  for (const max of [0.0004, 0.9, 7, 16.6, 83, 1234, 99999, 3e6]) {
    const { ticks, top } = niceTicks(max);
    assert.ok(top >= max, `${max} is below ${top}`);
    assert.equal(ticks[0], 0);
    assert.ok(ticks.length <= 8, `${max} has ${ticks.length} ticks`);
  }
});

test('niceTicks copes with nothing to show', () => {
  assert.deepEqual(niceTicks(0), { ticks: [0, 1], top: 1 });
  assert.deepEqual(niceTicks(-5), { ticks: [0, 1], top: 1 });
  assert.deepEqual(niceTicks(NaN), { ticks: [0, 1], top: 1 });
});

test('nearestIndex maps a position to a sample and stays inside', () => {
  assert.equal(nearestIndex(11, 0), 0);
  assert.equal(nearestIndex(11, 0.5), 5);
  assert.equal(nearestIndex(11, 1), 10);
  assert.equal(nearestIndex(11, -3), 0);
  assert.equal(nearestIndex(11, 7), 10);
  assert.equal(nearestIndex(1, 0.9), 0);
  assert.equal(nearestIndex(0, 0.5), 0);
});

test('stack puts series on top of each other', () => {
  const stacked = stack([[1, 2], [3, 4], [5, 6]]);

  assert.deepEqual(stacked[0], [{ bottom: 0, top: 1 }, { bottom: 0, top: 2 }]);
  assert.deepEqual(stacked[1], [{ bottom: 1, top: 4 }, { bottom: 2, top: 6 }]);
  assert.deepEqual(stacked[2], [{ bottom: 4, top: 9 }, { bottom: 6, top: 12 }]);
});

test('stack of nothing is nothing', () => {
  assert.deepEqual(stack([]), []);
});

test('highest is the highest value, or the highest sum when stacked', () => {
  const series = [[1, 5, 2], [4, 1, 2]];

  assert.equal(highest(series, false), 5);
  assert.equal(highest(series, true), 6);
  assert.equal(highest([], true), 0);
});

test('timeTickIndexes spreads labels evenly and includes both ends', () => {
  assert.deepEqual(timeTickIndexes(101, 5), [0, 25, 50, 75, 100]);
  assert.deepEqual(timeTickIndexes(3, 5), [0, 1, 2]);
  assert.deepEqual(timeTickIndexes(0, 5), []);
});

test('clock writes a time of day with two digits each', () => {
  assert.match(clock(Date.now()), /^\d\d:\d\d:\d\d$/);
  assert.equal(clock(new Date(2026, 0, 1, 3, 4, 5).getTime()), '03:04:05');
});
