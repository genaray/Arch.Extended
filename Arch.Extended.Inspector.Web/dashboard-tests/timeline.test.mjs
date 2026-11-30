import assert from 'node:assert/strict';
import { test } from 'node:test';
import { LANE_PADDING, ROW_HEIGHT, assignRows, buildLanes, groupThreads, isInView, lanesHeight, locate, spanAt, spikeAt, systemOf } from '../wwwroot/lib/timeline-lanes.js';
import {
  MIN_VIEW_US, clampView, duration, effectiveView, fullView, niceStep, panView, timeTicks, toTime, toX, trailingView, viewAround, viewAroundSpike, zoomView
} from '../wwwroot/lib/timeline-view.js';

const span = (name, thread, startUs, durationUs) => ({ name, thread, core: 0, startUs, durationUs });
const WINDOW = 2_000_000;

test('spans of one system share a name, whatever the phase', () => {
  assert.equal(systemOf('MovementSystem.Update'), 'MovementSystem');
  assert.equal(systemOf('MovementSystem.BeforeUpdate'), 'MovementSystem');
  assert.equal(systemOf('Fill'), 'Fill');
  assert.equal(systemOf('.hidden'), '.hidden');
});

test('the full view is the whole window and the trailing view is its end', () => {
  assert.deepEqual(fullView(WINDOW), { startUs: 0, endUs: WINDOW });
  assert.deepEqual(trailingView(WINDOW, 500), { startUs: 1_500_000, endUs: WINDOW });
  assert.deepEqual(trailingView(WINDOW, 60_000), fullView(WINDOW), 'a trailing view longer than the window is the window');
});

test('clampView keeps a view inside the window and wide enough', () => {
  assert.deepEqual(clampView({ startUs: -500, endUs: 1500 }, WINDOW), { startUs: 0, endUs: 2000 }, 'it is moved, not shrunk');
  assert.deepEqual(clampView({ startUs: WINDOW - 100, endUs: WINDOW + 900 }, WINDOW), { startUs: WINDOW - 1000, endUs: WINDOW });
  const tiny = clampView({ startUs: 1000, endUs: 1010 }, WINDOW);
  assert.equal(tiny.endUs - tiny.startUs, MIN_VIEW_US);
});

test('zooming keeps the point under the pointer where it is', () => {
  const view = { startUs: 0, endUs: 1_000_000 };
  const zoomed = zoomView(view, 250_000, 0.5, WINDOW);

  assert.equal(zoomed.endUs - zoomed.startUs, 500_000);
  assert.equal((250_000 - zoomed.startUs) / 500_000, 0.25, 'the point stays a quarter in');
});

test('zooming out stops at the window and zooming in at the smallest view', () => {
  assert.deepEqual(zoomView({ startUs: 0, endUs: 1_500_000 }, 500_000, 10, WINDOW), fullView(WINDOW));
  const closest = zoomView({ startUs: 0, endUs: 1000 }, 500, 0.001, WINDOW);
  assert.equal(closest.endUs - closest.startUs, MIN_VIEW_US);
});

test('panning moves the view and stops at the ends of the window', () => {
  const view = { startUs: 500_000, endUs: 700_000 };

  assert.deepEqual(panView(view, 100_000, WINDOW), { startUs: 600_000, endUs: 800_000 });
  assert.deepEqual(panView(view, -9_000_000, WINDOW), { startUs: 0, endUs: 200_000 });
  assert.deepEqual(panView(view, 9_000_000, WINDOW), { startUs: WINDOW - 200_000, endUs: WINDOW });
});

test('niceStep rounds up to 1, 2 or 5 times a power of ten', () => {
  assert.equal(niceStep(1), 1);
  assert.equal(niceStep(1.1), 2);
  assert.equal(niceStep(3), 5);
  assert.equal(niceStep(7), 10);
  assert.equal(niceStep(340_000), 500_000);
  assert.equal(niceStep(0.03), 0.05);
});

test('timeTicks count back from now, at round distances', () => {
  const ticks = timeTicks(fullView(WINDOW), WINDOW);

  assert.deepEqual(ticks.map(tick => tick.label), ['−2 s', '−1.5 s', '−1 s', '−0.5 s', 'now']);
  assert.deepEqual(ticks.map(tick => tick.us), [0, 500_000, 1_000_000, 1_500_000, 2_000_000]);
});

test('timeTicks of a small view use the unit that fits', () => {
  const ticks = timeTicks({ startUs: WINDOW - 10_000, endUs: WINDOW }, WINDOW);

  assert.equal(ticks.at(-1).label, 'now');
  assert.ok(ticks.every(tick => tick.us >= WINDOW - 10_000 && tick.us <= WINDOW));
  assert.ok(ticks.slice(0, -1).every(tick => tick.label.endsWith(' ms')), ticks.map(tick => tick.label).join(' '));
  assert.equal(timeTicks({ startUs: WINDOW - 400, endUs: WINDOW }, WINDOW)[0].label.endsWith(' µs'), true);
});

test('duration writes a length with the unit that fits', () => {
  assert.equal(duration(250), '250 µs');
  assert.equal(duration(1500), '1.5 ms');
  assert.equal(duration(2_500_000), '2.5 s');
  assert.equal(duration(1000), '1 ms');
  assert.equal(duration(999.9), '999.9 µs');
});

test('a span inside another span goes one row below it', () => {
  const rows = assignRows([span('Group', 1, 0, 100), span('A', 1, 10, 20), span('B', 1, 40, 20), span('Next', 1, 120, 10)]);
  const rowOf = name => rows.find(item => item.span.name === name).row;

  assert.deepEqual(['Group', 'A', 'B', 'Next'].map(rowOf), [0, 1, 1, 0]);
});

test('spans that start together are nested, the longer one on top', () => {
  const rows = assignRows([span('Short', 1, 0, 10), span('Long', 1, 0, 100)]);

  assert.deepEqual(rows.map(item => [item.span.name, item.row]), [['Long', 0], ['Short', 1]]);
});

test('spans in a row after each other stay in one row', () => {
  assert.deepEqual(assignRows([span('A', 1, 0, 10), span('B', 1, 10, 10), span('C', 1, 20, 10)]).map(item => item.row), [0, 0, 0]);
});

test('isInView is true for spans that reach into the view', () => {
  const view = { startUs: 100, endUs: 200 };

  assert.equal(isInView(span('x', 1, 150, 10), view), true);
  assert.equal(isInView(span('x', 1, 50, 100), view), true, 'it begins before');
  assert.equal(isInView(span('x', 1, 190, 100), view), true, 'it ends after');
  assert.equal(isInView(span('x', 1, 0, 100), view), false, 'it ends where the view starts');
  assert.equal(isInView(span('x', 1, 200, 10), view), false);
});

const trace = {
  threads: [{ id: 2, name: 'worker' }, { id: 1, name: 'main' }, { id: 3, name: 'idle' }],
  spans: [span('Update.Update', 1, 0, 1000), span('A.Update', 1, 100, 200), span('B.Update', 2, 500, 100)]
};

test('buildLanes makes a lane per thread in the order of their ids, one row for each level of nesting', () => {
  const lanes = buildLanes(trace, { view: fullView(WINDOW), hideIdle: false });

  assert.deepEqual(lanes.map(lane => lane.thread.name), ['main', 'worker', 'idle']);
  assert.deepEqual(lanes.map(lane => lane.rows), [2, 1, 1]);
  assert.equal(lanes[0].height, 2 * ROW_HEIGHT + 2 * LANE_PADDING);
  assert.equal(lanes[1].top, lanes[0].height);
  assert.equal(lanesHeight(lanes), lanes.reduce((sum, lane) => sum + lane.height, 0));
});

test('buildLanes can leave out threads that have nothing to show', () => {
  const lanes = buildLanes(trace, { view: fullView(WINDOW), hideIdle: true });
  assert.deepEqual(lanes.map(lane => lane.thread.name), ['main', 'worker']);

  const zoomed = buildLanes(trace, { view: { startUs: 450, endUs: 700 }, hideIdle: true });
  assert.deepEqual(zoomed.map(lane => lane.thread.name), ['main', 'worker'], 'the update span of main reaches into the view');
  assert.equal(zoomed[0].items.length, 1);
});

test('buildLanes leaves out the systems that were hidden', () => {
  const lanes = buildLanes(trace, { view: fullView(WINDOW), hideIdle: true, hiddenSystems: new Set(['B']) });

  assert.deepEqual(lanes.map(lane => lane.thread.name), ['main']);
});

test('lanesHeight of nothing is zero', () => {
  assert.equal(lanesHeight([]), 0);
});

test('locate finds the lane and row at a height', () => {
  const lanes = buildLanes(trace, { view: fullView(WINDOW), hideIdle: true });
  const second = locate(lanes, lanes[0].height + LANE_PADDING + 2);

  assert.equal(second.lane.thread.name, 'worker');
  assert.equal(second.row, 0);
  assert.equal(locate(lanes, LANE_PADDING + ROW_HEIGHT + 2).row, 1);
  assert.equal(locate(lanes, 1), null, 'the padding above a lane holds no row');
  assert.equal(locate(lanes, 10_000), null);
});

test('spanAt finds the span of a row at a time', () => {
  const lane = buildLanes(trace, { view: fullView(WINDOW), hideIdle: true })[0];

  assert.equal(spanAt(lane, 0, 900).name, 'Update.Update');
  assert.equal(spanAt(lane, 1, 150).name, 'A.Update');
  assert.equal(spanAt(lane, 1, 900), null);
});

test('the shown view is what the user moved to, else the chosen last part, else everything', () => {
  const moved = { startUs: 10_000, endUs: 20_000 };

  assert.deepEqual(effectiveView({ view: moved, presetMs: 100 }, WINDOW), moved, 'a view wins over a preset');
  assert.deepEqual(effectiveView({ view: null, presetMs: 100 }, WINDOW), trailingView(WINDOW, 100));
  assert.deepEqual(effectiveView({ view: null, presetMs: null }, WINDOW), fullView(WINDOW));
});

test('a view that does not fit the window anymore is brought back into it', () => {
  assert.deepEqual(effectiveView({ view: { startUs: 1_990_000, endUs: 2_020_000 }, presetMs: null }, WINDOW), { startUs: 1_970_000, endUs: WINDOW });
});

test('toX and toTime are the inverse of each other', () => {
  const view = { startUs: 1000, endUs: 3000 };
  const plot = { left: 200, width: 1000 };

  assert.equal(toX(1000, view, plot), 200);
  assert.equal(toX(3000, view, plot), 1200);
  assert.equal(toX(2000, view, plot), 700);
  assert.equal(toTime(700, view, plot), 2000);
  assert.equal(toTime(toX(1234, view, plot), view, plot), 1234);
});

test('spikeAt finds the slow run that covers a time on one of some threads', () => {
  const spikes = [{ thread: 1, startUs: 1000, durationMs: 2, name: 'A' }, { thread: 2, startUs: 1000, durationMs: 2, name: 'B' }];

  assert.equal(spikeAt(spikes, new Set([1]), 2000).name, 'A');
  assert.equal(spikeAt(spikes, new Set([2, 5]), 1000).name, 'B');
  assert.equal(spikeAt(spikes, new Set([1]), 3001), null, 'after the run');
  assert.equal(spikeAt(spikes, new Set([3]), 2000), null, 'on another thread');
});

const pool = [
  { id: 1, name: 'Main' },
  { id: 5, name: 'JobScheduler worker 2' },
  { id: 3, name: 'JobScheduler worker 0' },
  { id: 4, name: 'JobScheduler worker 1' },
  { id: 9, name: 'Audio' }
];

test('threads of a pool are one entry, the other threads stay as they are', () => {
  const entries = groupThreads(pool, true);

  assert.deepEqual(entries.map(entry => entry.thread.name), ['Main', 'JobScheduler worker ×3', 'Audio']);
  assert.deepEqual([...entries[1].threadIds].sort(), [3, 4, 5]);
  assert.equal(entries[1].grouped, true);
  assert.equal(entries[1].thread.id, 3, 'the entry stands for the first thread of the pool');
});

test('without grouping every thread is an entry of its own, in the order of the ids', () => {
  assert.deepEqual(groupThreads(pool, false).map(entry => entry.thread.id), [1, 3, 4, 5, 9]);
});

test('a pool of fewer than three threads is not worth grouping', () => {
  const two = [{ id: 1, name: 'Worker 1' }, { id: 2, name: 'Worker 2' }];

  assert.deepEqual(groupThreads(two, true).map(entry => entry.thread.name), ['Worker 1', 'Worker 2']);
});

test('threads with a name that is only a number keep it', () => {
  assert.deepEqual(groupThreads([{ id: 1, name: '42' }], true).map(entry => entry.thread.name), ['42']);
});

test('the spans of a pool lie in one lane, the work at the same time in rows below each other', () => {
  const workers = { threads: pool, spans: [span('A.Update', 3, 0, 100), span('B.Update', 4, 50, 100), span('C.Update', 5, 200, 10)] };
  const lanes = buildLanes(workers, { view: fullView(WINDOW), hideIdle: true, groupPools: true });

  assert.deepEqual(lanes.map(lane => lane.thread.name), ['JobScheduler worker ×3']);
  assert.equal(lanes[0].items.length, 3);
  assert.equal(lanes[0].rows, 2, 'the first two ran at the same time');
});

test('viewAround shows something with room on both sides, and keeps it in the middle', () => {
  const view = viewAround(10_000, 4_000, 0.5);

  assert.equal(view.endUs - view.startUs, 8_000);
  assert.equal((view.startUs + view.endUs) / 2, 12_000, 'the middle of the thing');
});

test('viewAround never gives a view shorter than a millisecond', () => {
  const view = viewAround(5_000, 10, 1);

  assert.equal(view.endUs - view.startUs, 1000);
  assert.ok(view.startUs < 5_000 && view.endUs > 5_010);
});

// ---- the view around a slow run ---------------------------------------------------------------

const slowRun = (changes = {}) => ({ name: 'Movement', durationMs: 12, startUs: 500_000, allocatedBytes: 0, collectionGeneration: -1, ...changes });

test('the view around a spike has room on both sides and keeps the run in the middle', () => {
  const view = viewAroundSpike(slowRun());

  assert.equal(view.endUs - view.startUs, 36_000);
  assert.equal(view.startUs, 500_000 - 12_000);
  assert.equal((view.startUs + view.endUs) / 2, 500_000 + 6_000, 'the middle of the view is the middle of the run');
});

test('the view around a very short spike is at least a millisecond wide', () => {
  const view = viewAroundSpike(slowRun({ durationMs: 0.1, startUs: 5_000 }));

  assert.equal(view.endUs - view.startUs, 1_000);
  assert.ok(view.startUs < 5_000 && view.endUs > 5_100);
});
