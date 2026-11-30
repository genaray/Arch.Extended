import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ago, bytes, clipMiddle, decimal, formatValue, ms, number, percent, plural, summarize, unitName } from '../wwwroot/lib/format.js';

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

test('ago says how long ago something was', () => {
  assert.equal(ago(0), 'just now');
  assert.equal(ago(1_400), 'just now');
  assert.equal(ago(12_000), '12 s ago');
  assert.equal(ago(3 * 60_000), '3 min ago');
  assert.equal(ago(2 * 3_600_000), '2 h ago');
  assert.equal(ago(-5000), 'just now', 'a clock that is a little off does not give negative times');
});

test('clipMiddle keeps the end of a name, where threads of one pool differ', () => {
  assert.equal(clipMiddle('Main', 24), 'Main');
  assert.notEqual(clipMiddle('JobScheduler worker 4', 14), clipMiddle('JobScheduler worker 5', 14));
  assert.equal(clipMiddle('JobScheduler worker 4', 14).length, 14);
  assert.ok(clipMiddle('JobScheduler worker 4', 14).endsWith('er 4'));
});

// ---- metrics with a unit ----------------------------------------------------------------------

test('unitName says units the way people do', () => {
  assert.equal(unitName('By'), 'bytes');
  assert.equal(unitName('s'), 'seconds');
  assert.equal(unitName('1'), 'ratio');
  assert.equal(unitName('{entity}'), 'count');
  assert.equal(unitName('{change}/s'), 'count per second');
  assert.equal(unitName(''), '');
  assert.equal(unitName(undefined), '');
});

test('formatValue follows the unit', () => {
  assert.equal(formatValue('By', 2048), '2.0 KiB');
  assert.equal(formatValue('s', 0.0125), '12.5 ms');
  assert.equal(formatValue('1', 0.5), '0.50');
  assert.equal(formatValue('{entity}', 1234), '1,234');
  assert.equal(formatValue('{change}/s', 25), '25/s');
  assert.equal(formatValue('{change}/s', 2.5), '2.50/s');
});

test('summarize describes one series by its value and several by their number', () => {
  assert.equal(summarize({ type: 'gauge', unit: 'By', series: [{ labels: {}, value: 1024 }] }), '1.0 KiB');
  assert.equal(summarize({ type: 'gauge', unit: '{entity}', series: [{ value: 1 }, { value: 2 }] }), '2 series');
  assert.equal(summarize({ type: 'gauge', unit: '', series: [] }), '');
});

test('summarize shows the average of a histogram', () => {
  const metric = { type: 'histogram', unit: 's', series: [{ count: 2, sum: 0.004 }, { count: 2, sum: 0.008 }] };

  assert.equal(summarize(metric), '4 values, 3.00 ms on average');
  assert.equal(summarize({ type: 'histogram', unit: 's', series: [{ count: 0, sum: 0 }] }), '0 values, 0 ms on average');
});
