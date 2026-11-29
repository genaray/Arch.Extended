import assert from 'node:assert/strict';
import { test } from 'node:test';
import { bytes, decimal, ms, number, percent, plural } from '../wwwroot/lib/format.js';

test('bytes uses the largest binary unit and keeps the number short', () => {
  assert.equal(bytes(0), '0 B');
  assert.equal(bytes(512), '512 B');
  assert.equal(bytes(1024), '1.0 KiB');
  assert.equal(bytes(1536), '1.5 KiB');
  assert.equal(bytes(2.5 * 1024 * 1024), '2.5 MiB');
  assert.equal(bytes(300 * 1024 * 1024), '300 MiB');
  assert.equal(bytes(5 * 1024 ** 4), '5.0 TiB');
});

test('ms shows as many digits as are worth reading', () => {
  assert.equal(ms(0), '0 ms');
  assert.equal(ms(0.0456), '0.046 ms');
  assert.equal(ms(1.234), '1.23 ms');
  assert.equal(ms(12.34), '12.3 ms');
  assert.equal(ms(123.4), '123 ms');
});

test('percent shows a decimal only for small shares', () => {
  assert.equal(percent(0), '0%');
  assert.equal(percent(0.054), '5.4%');
  assert.equal(percent(0.5), '50%');
  assert.equal(percent(1), '100%');
});

test('numbers are grouped the same way on every machine', () => {
  assert.equal(number(1234567), '1,234,567');
  assert.equal(number(0.4), '0');
  assert.equal(decimal(1.005, 1), '1.0');
});

test('plural counts and chooses the form', () => {
  assert.equal(plural(1, 'archetype'), '1 archetype');
  assert.equal(plural(2, 'archetype'), '2 archetypes');
  assert.equal(plural(1000, 'entity', 'entities'), '1,000 entities');
});
