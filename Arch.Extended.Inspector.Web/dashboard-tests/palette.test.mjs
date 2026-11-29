import assert from 'node:assert/strict';
import { beforeEach, test } from 'node:test';
import { PALETTE_SIZE, paletteSlot, resetPalette, vizColor, vizVar } from '../wwwroot/lib/palette.js';

beforeEach(resetPalette);

test('a name keeps its slot', () => {
  const first = paletteSlot('MovementSystem');
  paletteSlot('Other');

  assert.equal(paletteSlot('MovementSystem'), first);
  assert.equal(vizVar('MovementSystem'), `var(--viz-${first})`);
});

test('the first names never share a color', () => {
  const slots = Array.from({ length: PALETTE_SIZE }, (_, index) => paletteSlot(`System${index}`));

  assert.equal(new Set(slots).size, PALETTE_SIZE);
  assert.deepEqual(slots, [1, 2, 3, 4, 5, 6, 7, 8]);
});

test('more names than colors start over', () => {
  for (let index = 0; index < PALETTE_SIZE; index++) {
    paletteSlot(`System${index}`);
  }

  assert.equal(paletteSlot('Ninth'), 1);
  assert.equal(paletteSlot('Tenth'), 2);
});

test('slots stay inside the palette, whatever the name', () => {
  for (const name of ['', 'a', 'JobScheduler worker 12', '🙂', 'x'.repeat(500)]) {
    const slot = paletteSlot(name);
    assert.ok(Number.isInteger(slot) && slot >= 1 && slot <= PALETTE_SIZE, `${name}: ${slot}`);
  }
});

test('vizColor reads the resolved color of the theme', () => {
  const slot = paletteSlot('Move');
  const styles = { getPropertyValue: name => (name === `--viz-${slot}` ? ' #fba362 ' : '') };

  assert.equal(vizColor('Move', styles), '#fba362');
});
