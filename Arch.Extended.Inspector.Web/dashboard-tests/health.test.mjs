import assert from 'node:assert/strict';
import { test } from 'node:test';
import { NOTABLE_ALLOCATION_BYTES, OUTSIDE_SYSTEMS, RECENT_MS, attentionItems, breakdown, describeFrames, describeGc, frameStats, isHitch, spikeCause, summarizeGc } from '../wwwroot/lib/health.js';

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

// ---- slow runs --------------------------------------------------------------------------------

const slowRun = (changes = {}) => ({ name: 'Movement', durationMs: 12, startUs: 500_000, allocatedBytes: 0, collectionGeneration: -1, ...changes });

test('a garbage collection is the cause of a slow run, whatever else happened', () => {
  assert.deepEqual(spikeCause(slowRun({ collectionGeneration: 2, allocatedBytes: 10_000_000 })), { kind: 'gc', label: 'GC gen 2' });
  assert.deepEqual(spikeCause(slowRun({ collectionGeneration: 0 })), { kind: 'gc', label: 'GC gen 0' });
});

test('a large allocation is named, a small one is not', () => {
  assert.deepEqual(spikeCause(slowRun({ allocatedBytes: NOTABLE_ALLOCATION_BYTES })), { kind: 'allocation', label: 'Allocated 64.0 KiB' });
  assert.equal(spikeCause(slowRun({ allocatedBytes: NOTABLE_ALLOCATION_BYTES - 1 })).kind, 'unknown');
});

test('nothing measured gives an unknown cause', () => {
  assert.deepEqual(spikeCause(slowRun({ allocatedBytes: null })), { kind: 'unknown', label: 'Unknown' });
});

// ---- what needs attention ---------------------------------------------------------------------

const NOW = Date.parse('2026-01-01T12:00:00Z');
const finding = (severity, subject) => ({ severity, subject, message: `${subject} says so` });
const spike = (name, ageMs, durationMs, extra = {}) => ({ name, at: NOW - ageMs, durationMs, startUs: 1000, allocatedBytes: 0, collectionGeneration: -1, ...extra });
const state = (findings, spikes) => ({ capturedAt: '2026-01-01T12:00:00Z', findings, systems: { spikes } });

test('warnings come first, then systems with slow runs, then hints', () => {
  const items = attentionItems(state([finding('info', 'I'), finding('warning', 'W')], [spike('Movement', 1000, 5)]), 10);

  assert.deepEqual(items.map(item => [item.kind, item.title]), [['finding', 'W'], ['spikes', 'Movement'], ['finding', 'I']]);
  assert.deepEqual(items.map(item => item.tone), ['warn', 'warn', 'info']);
});

test('the slow runs of one system are one entry that tells how many and the worst', () => {
  const [item] = attentionItems(state([], [spike('Leaky', 1000, 5), spike('Leaky', 2000, 21, { collectionGeneration: 2 }), spike('Leaky', 3000, 9)]), 10);

  assert.equal(item.title, 'Leaky');
  assert.equal(item.text, '3 slow runs in the last minute, the worst took 21.0 ms (GC gen 2).');
  assert.equal(item.spike.durationMs, 21, 'the entry leads to the worst run');
});

test('one slow run is told in the singular and an unknown cause is not named', () => {
  const [item] = attentionItems(state([], [spike('Move', 1000, 2.5)]), 10);

  assert.equal(item.text, 'One slow run in the last minute, the worst took 2.5 ms.');
});

test('slow runs that are older than a minute are history', () => {
  const items = attentionItems(state([], [spike('Old', RECENT_MS + 1, 50), spike('Fresh', RECENT_MS, 5)]), 10);

  assert.deepEqual(items.map(item => item.title), ['Fresh']);
});

test('the list is cut at the limit, after the order was applied', () => {
  const items = attentionItems(state([finding('warning', 'A'), finding('warning', 'B'), finding('info', 'C')], [spike('S', 1, 5)]), 2);

  assert.deepEqual(items.map(item => item.title), ['A', 'B']);
});

test('nothing to report gives an empty list', () => {
  assert.deepEqual(attentionItems(state([], []), 5), []);
});

test('the entry leads to the worst run that the timeline still shows', () => {
  const [item] = attentionItems(state([], [spike('Leaky', 1000, 30, { startUs: null }), spike('Leaky', 2000, 9), spike('Leaky', 3000, 12)]), 10);

  assert.equal(item.text, '3 slow runs in the last minute, the worst took 30.0 ms.', 'the text is about the worst run of all');
  assert.equal(item.spike.durationMs, 12, 'the link is to a run that can be shown');
});

test('if the timeline shows none of the runs the entry leads to the worst one', () => {
  const [item] = attentionItems(state([], [spike('Leaky', 1000, 30, { startUs: null }), spike('Leaky', 2000, 9, { startUs: null })]), 10);

  assert.equal(item.spike.durationMs, 30);
});
