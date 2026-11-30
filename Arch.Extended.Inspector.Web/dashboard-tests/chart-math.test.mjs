import assert from 'node:assert/strict';
import { test } from 'node:test';
import { barLayout, clock, frameAt, highest, nearestIndex, niceTicks, sparklinePoints, stack, timeTickIndexes, treemap } from '../wwwroot/lib/chart-math.js';

// ---- charts over time -------------------------------------------------------------------------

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

// ---- sparkline --------------------------------------------------------------------------------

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

// ---- treemap ----------------------------------------------------------------------------------

const WIDTH = 1000;
const HEIGHT = 320;
const area = box => box.w * box.h;

function overlap(a, b) {
  const width = Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x);
  const height = Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y);
  return width > 1e-6 && height > 1e-6;
}

test('treemap gives every item an area in proportion to its value', () => {
  const items = [{ value: 50 }, { value: 30 }, { value: 15 }, { value: 5 }];

  const boxes = treemap(items, WIDTH, HEIGHT);

  assert.equal(boxes.length, 4);
  for (const box of boxes) {
    assert.ok(Math.abs(area(box) / (WIDTH * HEIGHT) - box.item.value / 100) < 1e-9);
  }
});

test('treemap fills the whole space and nothing overlaps', () => {
  const items = Array.from({ length: 23 }, (_, index) => ({ value: (index * 7) % 13 + 1 }));

  const boxes = treemap(items, WIDTH, HEIGHT);

  assert.ok(Math.abs(boxes.reduce((sum, box) => sum + area(box), 0) - WIDTH * HEIGHT) < 1e-6);
  for (const box of boxes) {
    assert.ok(box.x >= -1e-9 && box.y >= -1e-9 && box.x + box.w <= WIDTH + 1e-9 && box.y + box.h <= HEIGHT + 1e-9);
  }

  for (let first = 0; first < boxes.length; first++) {
    for (let second = first + 1; second < boxes.length; second++) {
      assert.ok(!overlap(boxes[first], boxes[second]), `${first} overlaps ${second}`);
    }
  }
});

test('treemap places the biggest item first and keeps the boxes that matter reasonably square', () => {
  const boxes = treemap([{ value: 1 }, { value: 100 }, { value: 40 }, { value: 40 }], WIDTH, HEIGHT);

  assert.equal(boxes[0].item.value, 100);

  // A tiny item can only get a thin sliver of what is left, so only boxes with a real share are judged.
  for (const box of boxes.filter(candidate => candidate.item.value >= 10)) {
    assert.ok(Math.max(box.w / box.h, box.h / box.w) < 6, `aspect ratio of ${box.item.value}`);
  }
});

test('treemap leaves out items without a positive value', () => {
  const boxes = treemap([{ value: 0 }, { value: -3 }, { value: 10 }], WIDTH, HEIGHT);

  assert.deepEqual(boxes.map(box => box.item.value), [10]);
  assert.ok(Math.abs(area(boxes[0]) - WIDTH * HEIGHT) < 1e-6);
});

test('treemap handles nothing to show', () => {
  assert.deepEqual(treemap([], WIDTH, HEIGHT), []);
  assert.deepEqual(treemap([{ value: 0 }], WIDTH, HEIGHT), []);
});

// ---- frame bars -------------------------------------------------------------------------------

test('barLayout gives every frame its place, with a gap, and never less than a pixel', () => {
  const bars = barLayout(4, { left: 100, width: 400 }, 2);

  assert.deepEqual(bars.map(bar => bar.x), [100, 200, 300, 400]);
  assert.ok(bars.every(bar => bar.width === 98));
  assert.equal(barLayout(1000, { left: 0, width: 100 })[0].width, 1);
  assert.deepEqual(barLayout(0, { left: 0, width: 100 }), []);
});

test('frameAt finds the frame under a place and nothing outside the bars', () => {
  const plot = { left: 100, width: 400 };

  assert.equal(frameAt(100, 4, plot), 0);
  assert.equal(frameAt(299, 4, plot), 1);
  assert.equal(frameAt(499, 4, plot), 3);
  assert.equal(frameAt(99, 4, plot), null);
  assert.equal(frameAt(500, 4, plot), null);
});
