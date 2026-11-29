import assert from 'node:assert/strict';
import { test } from 'node:test';
import { sparklinePoints } from '../wwwroot/lib/charts.js';

const parse = points => points.map(point => point.split(',').map(Number));

test('sparklinePoints needs at least two values', () => {
  assert.deepEqual(sparklinePoints([], 100, 20), []);
  assert.deepEqual(sparklinePoints([5], 100, 20), []);
});

test('sparklinePoints spreads the values over the width and the lowest to the highest over the height', () => {
  const points = parse(sparklinePoints([10, 30, 20], 100, 20, 2));

  assert.deepEqual(points.map(([x]) => x), [0, 50, 100]);
  assert.equal(points[1][1], 2, 'the highest value is at the top, inside the padding');
  assert.equal(points[0][1], 18, 'the lowest value is at the bottom, inside the padding');
  assert.equal(points[2][1], 10);
});

test('sparklinePoints draws a flat line through the middle instead of hugging an edge', () => {
  const points = parse(sparklinePoints([63624, 63624, 63624], 100, 20));

  assert.deepEqual(points.map(([, y]) => y), [10, 10, 10]);
});

test('sparklinePoints shows small changes of a large value', () => {
  const points = parse(sparklinePoints([1000000, 1000001], 100, 20, 2));

  assert.equal(points[0][1], 18);
  assert.equal(points[1][1], 2);
});
