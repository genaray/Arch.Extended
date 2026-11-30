import assert from 'node:assert/strict';
import { test } from 'node:test';
import { filterCommands } from '../wwwroot/lib/command-palette.js';

const commands = [
  { id: 'a', label: 'Go to Overview' },
  { id: 'b', label: 'Go to Systems' },
  { id: 'c', label: 'Show entities with Position' },
  { id: 'd', label: 'Pause updates' },
  { id: 'e', label: 'Systems report' }
];

test('an empty query keeps everything in order', () => {
  assert.deepEqual(filterCommands(commands, '').map(command => command.id), ['a', 'b', 'c', 'd', 'e']);
  assert.deepEqual(filterCommands(commands, '   ').map(command => command.id), ['a', 'b', 'c', 'd', 'e']);
});

test('every word has to match, in any order and case', () => {
  assert.deepEqual(filterCommands(commands, 'ENTITIES position').map(command => command.id), ['c']);
  assert.deepEqual(filterCommands(commands, 'position entities').map(command => command.id), ['c']);
  assert.deepEqual(filterCommands(commands, 'xyz'), []);
});

test('commands that start with the query come first', () => {
  assert.deepEqual(filterCommands(commands, 'systems').map(command => command.id), ['e', 'b']);
});
