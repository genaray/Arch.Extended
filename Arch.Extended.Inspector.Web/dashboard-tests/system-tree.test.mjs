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

// waitsFor is what the server plans: [system index among the siblings, reason] pairs.
const system = (name, reads, writes, waitsFor = [], blocks = false) => ({
  name, kind: 'System', reads, writes, declared: !blocks, blocksParallelism: blocks, waitsFor: waitsFor.map(([index, reason]) => ({ system: index, reason })), children: []
});
const group = (name, kind = 'ParallelGroup') => ({ name, kind, children: [] });

test('a system of a plain group runs one after another', () => {
  const move = system('Move', [], ['Position']);
  const schedule = explainSchedule(move, group('Update', 'Group'), [move]);

  assert.equal(schedule.mode, 'sequential');
  assert.ok(schedule.reasons[0].includes('Update runs its systems one after another'));
});

test('a system that runs alone says so, and that it waits for everything before it and is waited for by everything after it', () => {
  const legacy = system('Legacy', [], [], [], true);
  const schedule = explainSchedule(legacy, group('Update'), [legacy]);

  assert.equal(schedule.mode, 'alone');
  assert.ok(schedule.reasons[0].includes('waits for everything before it and everything after it waits for it'));
  assert.ok(schedule.reasons[0].includes('DescribeAccess'));
});

test('a conflict names the component and how the systems get in each other way', () => {
  const move = system('Move', ['Velocity'], ['Position']);
  const draw = system('Draw', ['Position'], [], [[0, 'Conflict']]);
  const audio = system('Audio', [], ['Sound']);
  const siblings = [move, draw, audio];

  assert.deepEqual(explainSchedule(draw, group('Update'), siblings).reasons, ['Waits for Move: Position, it reads, the other writes.']);
  assert.deepEqual(explainSchedule(move, group('Update'), siblings).reasons, ['Draw waits for it: Position, it writes, the other reads.']);
  assert.equal(explainSchedule(audio, group('Update'), siblings).reasons[0], 'Nothing in its group has to run before or after it, so it can run next to the others.');
});

test('two writers of one component get in each other way', () => {
  const first = system('First', [], ['Health']);
  const second = system('Second', [], ['Health'], [[0, 'Conflict']]);

  assert.deepEqual(explainSchedule(second, group('Update'), [first, second]).reasons, ['Waits for First: Health, both write it.']);
});

test('the server decides: systems that only read the same component do not wait for each other', () => {
  const first = system('First', ['Health'], []);
  const second = system('Second', ['Health'], []);

  assert.equal(explainSchedule(second, group('Update'), [first, second]).reasons[0].startsWith('Nothing'), true);
});

test('an ordering rule makes a system wait although they touch nothing in common', () => {
  const input = system('Input', [], ['Keys']);
  const move = system('Move', [], ['Position'], [[0, 'Order']]);
  const siblings = [input, move];

  assert.deepEqual(explainSchedule(move, group('Update'), siblings).reasons, ['Waits for Input, it is ordered after it.']);
  assert.deepEqual(explainSchedule(input, group('Update'), siblings).reasons, ['Move waits for it, it is ordered after this one.']);
});

test('a system that runs alone makes the ones after it wait, and waits for the ones before it', () => {
  const early = system('Early', [], ['X']);
  const legacy = system('Legacy', [], [], [[0, 'Barrier']], true);
  const late = system('Late', [], ['Y'], [[1, 'Barrier']]);
  const siblings = [early, legacy, late];

  assert.deepEqual(explainSchedule(early, group('Update'), siblings).reasons, ['Legacy waits for it, because that one runs alone.']);
  assert.deepEqual(explainSchedule(late, group('Update'), siblings).reasons, ['Waits for Legacy, which runs alone.']);
});

test('behind a barrier a system only lists the systems the plan says it waits for', () => {
  const legacy = system('Legacy', [], [], [], true);
  const write = system('Write', [], ['Health'], [[0, 'Barrier']]);
  const read = system('Read', ['Health'], [], [[0, 'Barrier'], [1, 'Conflict']]);
  const other = system('Other', [], ['Sound'], [[0, 'Barrier']]);
  const siblings = [legacy, write, read, other];

  assert.deepEqual(explainSchedule(read, group('Update'), siblings).reasons, ['Waits for Legacy, which runs alone.', 'Waits for Write: Health, it reads, the other writes.']);
  assert.deepEqual(explainSchedule(write, group('Update'), siblings).reasons, ['Waits for Legacy, which runs alone.', 'Read waits for it: Health, it writes, the other reads.']);
  assert.deepEqual(explainSchedule(other, group('Update'), siblings).reasons, ['Waits for Legacy, which runs alone.']);
});

test('a nested group runs alone, so the systems around it wait for it', () => {
  const move = system('Move', [], ['Position'], [[0, 'Barrier']]);
  const nested = { ...group('Nested'), writes: [], reads: [], blocksParallelism: true, waitsFor: [] };

  assert.deepEqual(explainSchedule(move, group('Update'), [nested, move]).reasons, ['Waits for Nested, which runs alone.']);
});
