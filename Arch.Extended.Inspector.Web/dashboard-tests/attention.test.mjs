import assert from 'node:assert/strict';
import { test } from 'node:test';
import { RECENT_MS, attentionItems } from '../wwwroot/lib/attention.js';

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
