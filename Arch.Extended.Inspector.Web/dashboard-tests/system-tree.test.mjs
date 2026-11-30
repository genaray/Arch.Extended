import assert from 'node:assert/strict';
import { test } from 'node:test';
import { explainSchedule, timingIndex, walk } from '../wwwroot/lib/system-tree.js';

const node = (name, children = []) => ({ name, children });

test('walk visits parents before their children and tells the depth', () => {
  const tree = [node('Root', [node('A', [node('A1')]), node('B')])];

  assert.deepEqual([...walk(tree)].map(({ node: item, depth }) => `${depth}:${item.name}`), ['0:Root', '1:A', '2:A1', '1:B']);
});

test('timingIndex finds timings by name and phase', () => {
  const state = { systems: { timings: [{ name: 'Move', phase: 'Update', meanMs: 1 }, { name: 'Move', phase: 'AfterUpdate', meanMs: 2 }] } };

  const index = timingIndex(state);

  assert.equal(index.get('Move|Update').meanMs, 1);
  assert.equal(index.get('Move|AfterUpdate').meanMs, 2);
  assert.equal(index.get('Move|BeforeUpdate'), undefined);
});

test('walk tells the parent of every node, a root has none', () => {
  const tree = [node('Root', [node('A', [node('A1')]), node('B')])];
  const parents = Object.fromEntries([...walk(tree)].map(({ node: item, parent }) => [item.name, parent?.name ?? null]));

  assert.deepEqual(parents, { Root: null, A: 'Root', A1: 'A', B: 'Root' });
});

// ---- why a system runs when it does ---------------------------------------------------------------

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
