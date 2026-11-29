import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ago } from '../wwwroot/lib/format.js';
import { NOTABLE_ALLOCATION_BYTES, spikeCause, spikesOf, viewAroundSpike } from '../wwwroot/lib/spikes.js';

const spike = (changes = {}) => ({ name: 'Movement', durationMs: 12, startUs: 500_000, allocatedBytes: 0, collectionGeneration: -1, ...changes });

test('a garbage collection is the cause of a slow run, whatever else happened', () => {
  assert.deepEqual(spikeCause(spike({ collectionGeneration: 2, allocatedBytes: 10_000_000 })), { kind: 'gc', label: 'GC gen 2' });
  assert.deepEqual(spikeCause(spike({ collectionGeneration: 0 })), { kind: 'gc', label: 'GC gen 0' });
});

test('a large allocation is named, a small one is not', () => {
  assert.deepEqual(spikeCause(spike({ allocatedBytes: NOTABLE_ALLOCATION_BYTES })), { kind: 'allocation', label: 'Allocated 64.0 KiB' });
  assert.equal(spikeCause(spike({ allocatedBytes: NOTABLE_ALLOCATION_BYTES - 1 })).kind, 'unknown');
});

test('nothing measured gives an unknown cause', () => {
  assert.deepEqual(spikeCause(spike({ allocatedBytes: null })), { kind: 'unknown', label: 'Unknown' });
});

test('the view around a spike has room on both sides and keeps the run in the middle', () => {
  const view = viewAroundSpike(spike());

  assert.equal(view.endUs - view.startUs, 36_000);
  assert.equal(view.startUs, 500_000 - 12_000);
  assert.equal((view.startUs + view.endUs) / 2, 500_000 + 6_000, 'the middle of the view is the middle of the run');
});

test('the view around a very short spike is at least a millisecond wide', () => {
  const view = viewAroundSpike(spike({ durationMs: 0.1, startUs: 5_000 }));

  assert.equal(view.endUs - view.startUs, 1_000);
  assert.ok(view.startUs < 5_000 && view.endUs > 5_100);
});

test('spikesOf picks the spikes of one system or keeps all', () => {
  const spikes = [spike({ name: 'A' }), spike({ name: 'B' }), spike({ name: 'A' })];

  assert.equal(spikesOf(spikes, 'A').length, 2);
  assert.equal(spikesOf(spikes, null).length, 3);
  assert.equal(spikesOf(spikes, 'C').length, 0);
});

test('ago says how long ago something was', () => {
  assert.equal(ago(0), 'just now');
  assert.equal(ago(1_400), 'just now');
  assert.equal(ago(12_000), '12 s ago');
  assert.equal(ago(3 * 60_000), '3 min ago');
  assert.equal(ago(2 * 3_600_000), '2 h ago');
  assert.equal(ago(-5000), 'just now', 'a clock that is a little off does not give negative times');
});
