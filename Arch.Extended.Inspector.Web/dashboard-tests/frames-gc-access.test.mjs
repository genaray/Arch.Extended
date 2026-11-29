import assert from 'node:assert/strict';
import { test } from 'node:test';
import { OUTSIDE_SYSTEMS, barLayout, breakdown, describeFrames, frameAt, frameStats, isHitch } from '../wwwroot/lib/frames.js';
import { describeGc, summarizeGc } from '../wwwroot/lib/gc.js';
import { explainSchedule } from '../wwwroot/lib/access.js';

// ---- frames -----------------------------------------------------------------------------------

test('frameStats tells the median, the 95th percentile, the worst frame and the hitches', () => {
  const intervals = [...Array(18).fill(16.7), 40, 18];
  const stats = frameStats(intervals);

  assert.equal(stats.count, 20);
  assert.equal(stats.medianMs, 16.7);
  assert.equal(stats.worstMs, 40);
  assert.equal(stats.p95Ms, 40);
  assert.equal(stats.hitches, 1);
});

test('frameStats of no frames is all zero', () => {
  assert.deepEqual(frameStats([]), { count: 0, medianMs: 0, p95Ms: 0, worstMs: 0, hitches: 0 });
});

test('a frame is a hitch if it is much longer than usual, not for a little jitter', () => {
  assert.equal(isHitch(17.5, 16.7), false);
  assert.equal(isHitch(24, 16.7), false, 'half as long again is below the extra time that counts');
  assert.equal(isHitch(26, 16.7), true);
  assert.equal(isHitch(9, 3), true, 'fast frames: four milliseconds more is a lot');
  assert.equal(isHitch(5, 3), false);
});

test('describeFrames says it in a sentence, and what to do if there are no frames', () => {
  assert.equal(describeFrames({ count: 300, medianMs: 16.7, p95Ms: 18.1, worstMs: 31, hitches: 4 }), 'Median 16.7 ms, 95th percentile 18.1 ms, worst 31.0 ms, 4 hitches in 300 frames.');
  assert.ok(describeFrames({ count: 10, medianMs: 1, p95Ms: 1, worstMs: 1, hitches: 0 }).includes('no hitches'));
  assert.ok(describeFrames({ count: 10, medianMs: 1, p95Ms: 1, worstMs: 1, hitches: 1 }).includes('one hitch'));
  assert.ok(describeFrames(frameStats([])).includes('Tick()'));
});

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

test('breakdown lists what the systems did, the longest first, and what is left of the frame', () => {
  const frames = { intervalMs: [16, 20], systems: [{ name: 'A', values: [2, 0] }, { name: 'B', values: [5, 1] }] };

  assert.deepEqual(breakdown(frames, 0), [{ name: 'B', ms: 5 }, { name: 'A', ms: 2 }, { name: OUTSIDE_SYSTEMS, ms: 9 }]);
  assert.deepEqual(breakdown(frames, 1), [{ name: 'B', ms: 1 }, { name: OUTSIDE_SYSTEMS, ms: 19 }], 'a system that did nothing is left out');
});

test('breakdown does not invent time outside the systems if they used all of it', () => {
  assert.deepEqual(breakdown({ intervalMs: [5], systems: [{ name: 'A', values: [5] }] }, 0), [{ name: 'A', ms: 5 }]);
});

// ---- gc ---------------------------------------------------------------------------------------

const history = {
  heapBytes: [1_000_000, 1_500_000, 4_000_000],
  gcCollections: [{ gen0: 1, gen1: 0, gen2: 0 }, { gen0: 2, gen1: 1, gen2: 0 }, { gen0: 0, gen1: 0, gen2: 1 }],
  gcPauseMs: [0.5, 2, 9.5]
};

test('summarizeGc adds up the collections and the pauses and tells how the heap changed', () => {
  assert.deepEqual(summarizeGc(history), { gen0: 3, gen1: 1, gen2: 1, pauseMs: 12, heapChange: 3_000_000 });
});

test('summarizeGc of a short history has no change of the heap', () => {
  assert.equal(summarizeGc({ heapBytes: [5], gcCollections: [{ gen0: 0, gen1: 0, gen2: 0 }], gcPauseMs: [0] }).heapChange, 0);
});

test('describeGc says what the collector did, and that it did nothing if so', () => {
  assert.equal(describeGc(summarizeGc(history)), '5 collections (3 young, 1 middle, 1 full), the game was stopped for 12.0 ms in total. The heap grew by 2.9 MiB.');
  assert.equal(describeGc({ gen0: 0, gen1: 0, gen2: 0, pauseMs: 0, heapChange: 0 }), 'The garbage collector did not run.');
  assert.ok(describeGc({ gen0: 0, gen1: 0, gen2: 0, pauseMs: 0, heapChange: -2048 }).endsWith('The heap shrank by 2.0 KiB.'));
});

// ---- access -----------------------------------------------------------------------------------

const system = (name, reads, writes, blocks = false) => ({ name, kind: 'System', reads, writes, declared: !blocks, blocksParallelism: blocks, children: [] });
const group = (name, kind = 'ParallelGroup') => ({ name, kind, children: [] });

test('a system of a plain group runs one after another', () => {
  const move = system('Move', [], ['Position']);
  const schedule = explainSchedule(move, group('Update', 'Group'), [move]);

  assert.equal(schedule.mode, 'sequential');
  assert.ok(schedule.reasons[0].includes('Update runs its systems one after another'));
});

test('a system that does not say what it touches runs alone', () => {
  const legacy = system('Legacy', [], [], true);
  const schedule = explainSchedule(legacy, group('Update'), [legacy]);

  assert.equal(schedule.mode, 'alone');
  assert.ok(schedule.reasons[0].includes('DescribeAccess'));
});

test('a system waits for an earlier one that writes what it uses, and the later ones wait for it', () => {
  const move = system('Move', ['Velocity'], ['Position']);
  const draw = system('Draw', ['Position'], []);
  const audio = system('Audio', [], ['Sound']);
  const siblings = [move, draw, audio];

  assert.deepEqual(explainSchedule(draw, group('Update'), siblings).reasons, ['Waits for Move: Position, it reads, the other writes.']);
  assert.deepEqual(explainSchedule(move, group('Update'), siblings).reasons, ['Draw waits for it: Position, it writes, the other reads.']);
  assert.equal(explainSchedule(audio, group('Update'), siblings).reasons[0], 'Nothing in its group touches the same data, so it can run next to the others.');
});

test('two writers of one component get in each other way', () => {
  const first = system('First', [], ['Health']);
  const second = system('Second', [], ['Health']);

  assert.deepEqual(explainSchedule(second, group('Update'), [first, second]).reasons, ['Waits for First: Health, both write it.']);
});

test('readers of the same component do not get in each other way', () => {
  const first = system('First', ['Health'], []);
  const second = system('Second', ['Health'], []);

  assert.equal(explainSchedule(second, group('Update'), [first, second]).reasons[0].startsWith('Nothing'), true);
});

test('a system that does not say what it touches makes the others around it wait', () => {
  const legacy = system('Legacy', [], [], true);
  const move = system('Move', [], ['Position']);
  const reasons = explainSchedule(move, group('Update'), [legacy, move]).reasons;

  assert.deepEqual(reasons, ['Waits for Legacy, which does not say what it touches.']);

  const early = system('Early', [], ['X']);
  assert.deepEqual(explainSchedule(early, group('Update'), [early, legacy]).reasons, ['Legacy waits for it, because that one does not say what it touches.']);
});

test('nested groups are not compared with systems', () => {
  const move = system('Move', [], ['Position']);
  const nested = { ...group('Nested'), writes: [], reads: [] };

  assert.equal(explainSchedule(move, group('Update'), [move, nested]).reasons[0].startsWith('Nothing'), true);
});
