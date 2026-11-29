import assert from 'node:assert/strict';
import { test } from 'node:test';
import { SNAPSHOT_FORMAT, SNAPSHOT_VERSION, createSnapshot, parseSnapshot, snapshotFileName } from '../wwwroot/lib/snapshot.js';
import { buildReport } from '../wwwroot/lib/report.js';

const state = {
  capturedAt: '2026-11-27T15:30:00.123Z',
  world: { id: 0, entities: 1500, archetypes: 2, allocatedBytes: 3_500_000, changesPerSecond: 120 },
  systems: {
    roots: [{
      name: 'Update', kind: 'ParallelGroup', children: [
        { name: 'Move', kind: 'System', children: [] },
        { name: 'Idle', kind: 'System', children: [] },
        { name: 'Spawn', kind: 'System', children: [] }
      ]
    }],
    timings: [
      { name: 'Move', phase: 'Update', count: 100, meanMs: 2.5, p95Ms: 4, allocation: { meanBytes: 2048 }, changes: { meanPerRun: 0 } },
      { name: 'Spawn', phase: 'Update', count: 100, meanMs: 0.5, p95Ms: 0.9, allocation: null, changes: null },
      { name: 'Idle', phase: 'Update', count: 0, meanMs: 0, p95Ms: 0 }
    ],
    spikes: []
  },
  trace: {},
  findings: [{ severity: 'warning', subject: 'Move', message: 'Move allocates 2 KiB per update.' }],
  history: { systemMs: [3, 3.2], heapBytes: [1000, 2000], gcCollections: [{ gen0: 1, gen1: 0, gen2: 0 }, { gen0: 0, gen1: 0, gen2: 0 }], gcPauseMs: [1, 0] },
  frames: { intervalMs: [16.7, 16.7, 16.7], systems: [] }
};

// ---- snapshot ---------------------------------------------------------------------------------

test('a snapshot reads back as it was saved', () => {
  const saved = new Date('2026-11-27T15:30:00Z');
  const result = parseSnapshot(JSON.stringify(createSnapshot(state, saved)));

  assert.equal(result.ok, true);
  assert.deepEqual(result.state, state);
  assert.equal(result.savedAt.getTime(), saved.getTime());
});

test('the file says what it is and which version wrote it', () => {
  const snapshot = createSnapshot(state);

  assert.equal(snapshot.format, SNAPSHOT_FORMAT);
  assert.equal(snapshot.version, SNAPSHOT_VERSION);
});

test('a file that is not a snapshot is refused with a reason', () => {
  assert.match(parseSnapshot('not json').message, /not JSON/);
  assert.match(parseSnapshot('{"hello":1}').message, /not a snapshot/);
  assert.match(parseSnapshot('null').message, /not a snapshot/);
  assert.equal(parseSnapshot('[]').ok, false);
});

test('a snapshot of a newer version is refused, one without parts is too', () => {
  assert.match(parseSnapshot(JSON.stringify({ format: SNAPSHOT_FORMAT, version: SNAPSHOT_VERSION + 1, state })).message, /newer version/);
  const { frames, ...incomplete } = state;
  assert.match(parseSnapshot(JSON.stringify({ format: SNAPSHOT_FORMAT, version: 1, state: incomplete })).message, /lacks frames/);
  assert.match(parseSnapshot(JSON.stringify({ format: SNAPSHOT_FORMAT, version: 1 })).message, /lacks world, systems/);
});

test('the file name sorts by time and has no colons', () => {
  assert.equal(snapshotFileName(new Date('2026-11-27T15:30:05Z')), 'arch-inspector-2026-11-27-153005.json');
});

// ---- report -----------------------------------------------------------------------------------

test('the report names the moment and the world', () => {
  const report = buildReport(state);

  assert.ok(report.startsWith('# Arch Inspector report\n'));
  assert.ok(report.includes('2026-11-27 15:30:00 UTC · world 0 · 1,500 entities in 2 archetypes (3.3 MiB)'));
});

test('the report has the figures, the findings and the slowest systems', () => {
  const report = buildReport(state);

  assert.ok(report.includes('- System time: 3.20 ms per update, 19% of a 60 fps frame'));
  assert.ok(report.includes('- Structural changes: 120 per second'));
  assert.ok(report.includes('- Frames: Median 16.7 ms'));
  assert.ok(report.includes('- Garbage collector: 1 collection'));
  assert.ok(report.includes('- Move allocates 2 KiB per update.'));
  assert.ok(report.includes('| Move | 2.50 ms | 4.00 ms | 2.0 KiB | 0.0 |'));
  assert.ok(report.includes('| Spawn | 0.500 ms | 0.900 ms | - | - |'));
});

test('the report leaves out systems that did not run and lists the slowest first', () => {
  const report = buildReport(state);

  assert.ok(!report.includes('Idle'));
  assert.ok(report.indexOf('| Move |') < report.indexOf('| Spawn |'));
});

test('the report says so when there is nothing to look at', () => {
  const calm = { ...state, findings: [], systems: { ...state.systems, timings: [] } };
  const report = buildReport(calm);

  assert.ok(report.includes('Nothing. The advisors found nothing'));
  assert.ok(!report.includes('## Slowest systems'));
});
