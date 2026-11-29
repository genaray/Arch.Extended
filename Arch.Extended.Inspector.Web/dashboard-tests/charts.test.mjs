import assert from 'node:assert/strict';
import { test } from 'node:test';
import { treemap } from '../wwwroot/lib/charts.js';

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
