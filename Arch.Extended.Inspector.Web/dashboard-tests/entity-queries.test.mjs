import assert from 'node:assert/strict';
import { test } from 'node:test';
import { DEFAULT_QUERY, HISTORY_POINTS, compareEntities, appendHistory, changedPaths, numericValues, summarizeSeries, describeWhere, operatorsFor, shortName, detailsToPlain, entitiesUrl, entityKey, entityUrl, flatten, pageRange, queryKey, toPlain } from '../wwwroot/lib/entity-queries.js';
import { hashFor, parseHash } from '../wwwroot/views/index.js';

const value = (name, kind, text, children) => ({ name, type: 't', kind, text, children });

const details = {
  id: 7,
  version: 2,
  archetype: 'Position + Named',
  components: [
    { name: 'Position', value: value('Position', 'Struct', '{ X: 1, Y: 2 }', [value('X', 'Number', '1'), value('Y', 'Number', '2')]) },
    { name: 'Named', value: value('Named', 'Struct', '{ Name: hero }', [value('Name', 'Text', 'hero')]) }
  ]
};

test('entitiesUrl lists every filter and leaves empty lists out', () => {
  const url = entitiesUrl({ with: ['A.Position', 'A.Velocity'], any: [], without: ['A.Dead'], skip: 200, take: 100 });

  assert.equal(url, '/api/entities?with=A.Position&with=A.Velocity&without=A.Dead&skip=200&take=100');
});

test('entitiesUrl escapes names', () => {
  assert.equal(entitiesUrl({ with: ['A+B&C'], any: [], without: [], skip: 0, take: 10 }), '/api/entities?with=A%2BB%26C&skip=0&take=10');
});

test('an entity is addressed by id and version', () => {
  assert.equal(entityUrl(7, 2), '/api/entities/7/2');
  assert.equal(entityKey(7, 2), '7:2');
  assert.notEqual(entityKey(7, 2), entityKey(7, 3));
});

test('queryKey is the same exactly for the same question', () => {
  const query = { with: ['A'], any: [], without: [], skip: 0, take: 100 };

  assert.equal(queryKey(query), queryKey({ ...query }));
  assert.notEqual(queryKey(query), queryKey({ ...query, skip: 100 }));
  assert.notEqual(queryKey(query), queryKey({ ...query, with: ['B'] }));
  assert.notEqual(queryKey(query), queryKey({ ...query, without: ['A'] }));
});

test('flatten gives every part of an entity a path', () => {
  const parts = flatten(details);

  assert.equal(parts.get('Position'), '{ X: 1, Y: 2 }');
  assert.equal(parts.get('Position/X'), '1');
  assert.equal(parts.get('Named/Name'), 'hero');
  assert.equal(parts.size, 5);
});

test('changedPaths finds what is different and ignores what is new', () => {
  const before = new Map([['Position/X', '1'], ['Position/Y', '2'], ['Gone/Z', '9']]);
  const after = new Map([['Position/X', '1.5'], ['Position/Y', '2'], ['Added/W', '3']]);

  assert.deepEqual(changedPaths(before, after), ['Position/X']);
  assert.deepEqual(changedPaths(after, after), []);
});

test('toPlain turns values into plain data', () => {
  assert.deepEqual(toPlain(details.components[0].value), { X: 1, Y: 2 });
  assert.equal(toPlain(value('f', 'Boolean', 'true')), true);
  assert.equal(toPlain(value('f', 'Boolean', 'false')), false);
  assert.equal(toPlain(value('f', 'Null', 'null')), null);
  assert.equal(toPlain(value('f', 'Text', 'hi')), 'hi');
  assert.equal(toPlain(value('f', 'Enum', 'Run (1)')), 'Run (1)');
  assert.equal(toPlain(value('f', 'Number', '0xFF')), '0xFF', 'a pointer stays text');
  assert.equal(toPlain(value('f', 'Number', 'NaN')), 'NaN');
  assert.deepEqual(toPlain(value('f', 'Collection', '2 items', [value('[0]', 'Number', '5'), value('[1]', 'Number', '6')])), [5, 6]);
});

test('detailsToPlain describes the entity for a bug report', () => {
  assert.deepEqual(detailsToPlain(details), {
    entity: 7,
    version: 2,
    archetype: 'Position + Named',
    components: { Position: { X: 1, Y: 2 }, Named: { Name: 'hero' } }
  });
});

test('pageRange counts the way people do', () => {
  assert.equal(pageRange({ total: 3000, skip: 0, items: new Array(100) }), '1–100 of 3,000');
  assert.equal(pageRange({ total: 3000, skip: 2900, items: new Array(100) }), '2,901–3,000 of 3,000');
  assert.equal(pageRange({ total: 0, skip: 0, items: [] }), 'No entities');
});

test('parseHash reads the view and the entity of an address', () => {
  assert.deepEqual(parseHash('#entities/7.2'), { view: 'entities', entity: { id: 7, version: 2 } });
  assert.deepEqual(parseHash('#world'), { view: 'world', entity: null });
  assert.deepEqual(parseHash(''), { view: '', entity: null });
});

test('parseHash ignores an entity that is not written as id.version', () => {
  for (const hash of ['#entities/7', '#entities/a.b', '#entities/7.2.3', '#entities/-1.2', '#entities/7.']) {
    assert.equal(parseHash(hash).entity, null, hash);
  }
});

test('hashFor writes addresses that parseHash reads back', () => {
  assert.equal(hashFor('entities', { id: 7, version: 2 }), '#entities/7.2');
  assert.equal(hashFor('entities', null), '#entities');
  assert.equal(hashFor('world', { id: 7, version: 2 }), '#world', 'only the entity view has entities');
  assert.deepEqual(parseHash(hashFor('entities', { id: 12, version: 3 })), { view: 'entities', entity: { id: 12, version: 3 } });
});

test('entitiesUrl writes a filter on a value as component, field, operator and value', () => {
  const where = [{ component: 'A.Position', path: 'Vector2.X', op: '>', value: '500' }];

  assert.equal(entitiesUrl({ ...DEFAULT_QUERY, where }), '/api/entities?where=A.Position%7CVector2.X%7C%3E%7C500&skip=0&take=100');
});

test('entitiesUrl keeps a value that has a bar in it', () => {
  const url = new URL(entitiesUrl({ ...DEFAULT_QUERY, where: [{ component: 'N', path: 'Name', op: '==', value: 'a|b' }] }), 'http://x');

  assert.equal(url.searchParams.get('where'), 'N|Name|==|a|b');
});

test('queries with other values are other queries', () => {
  const one = { ...DEFAULT_QUERY, where: [{ component: 'A', path: 'X', op: '>', value: '1' }] };
  const two = { ...DEFAULT_QUERY, where: [{ component: 'A', path: 'X', op: '>', value: '2' }] };

  assert.notEqual(queryKey(one), queryKey(two));
  assert.equal(queryKey(DEFAULT_QUERY), queryKey({ ...DEFAULT_QUERY, where: undefined }));
});

test('every kind of field has comparisons, and only numbers can be ordered', () => {
  assert.deepEqual(operatorsFor('Number'), ['<', '<=', '==', '!=', '>=', '>']);
  assert.deepEqual(operatorsFor('Boolean'), ['==', '!=']);
  assert.ok(operatorsFor('Text').includes('contains'));
  assert.deepEqual(operatorsFor('Unknown'), ['==', '!=']);
});

test('describeWhere reads like what was asked', () => {
  assert.equal(describeWhere({ path: 'X', op: '>', value: '500' }), 'X > 500');
  assert.equal(describeWhere({ path: 'Name', op: '==', value: '' }), 'Name == ""');
});

test('shortName keeps what comes after the last dot', () => {
  assert.equal(shortName('Arch.Extended.Position'), 'Position');
  assert.equal(shortName('Position'), 'Position');
});

test('numericValues finds the numbers of an entity by the same paths as flatten', () => {
  const numbers = numericValues(details);

  assert.deepEqual([...numbers], [['Position/X', 1], ['Position/Y', 2]]);
  assert.ok([...numbers.keys()].every(path => flatten(details).has(path)));
});

test('numericValues leaves out what is not a plain number', () => {
  const odd = {
    components: [{
      name: 'C',
      value: value('C', 'Struct', '{}', [
        value('Hex', 'Number', '0xFF'),
        value('Infinite', 'Number', 'Infinity'),
        value('Name', 'Text', '5'),
        value('Flag', 'Boolean', 'true'),
        value('Nested', 'Number', '7', [value('Inner', 'Number', '8')]),
        value('Fine', 'Number', '-0.5')
      ])
    }]
  };

  assert.deepEqual([...numericValues(odd)], [['C/Nested/Inner', 8], ['C/Fine', -0.5]]);
});

test('appendHistory keeps readings per number and forgets the oldest', () => {
  const history = new Map();
  appendHistory(history, new Map([['A', 1], ['B', 10]]), 3);
  appendHistory(history, new Map([['A', 2]]), 3);
  appendHistory(history, new Map([['A', 3], ['B', 20]]), 3);
  appendHistory(history, new Map([['A', 4]]), 3);

  assert.deepEqual(history.get('A'), [2, 3, 4]);
  assert.deepEqual(history.get('B'), [10, 20]);
  assert.ok(HISTORY_POINTS >= 60, 'a minute of readings or more');
});

test('summarizeSeries tells the range and the latest reading', () => {
  assert.deepEqual(summarizeSeries([3, 9, 1, 4]), { min: 1, max: 9, last: 4 });
});

const other = {
  id: 9,
  version: 1,
  archetype: 'Position + Health',
  components: [
    { name: 'Position', value: value('Position', 'Struct', '{ X: 1, Y: 5 }', [value('X', 'Number', '1'), value('Y', 'Number', '5')]) },
    { name: 'Health', value: value('Health', 'Struct', '{ Points: 3 }', [value('Points', 'Number', '3')]) }
  ]
};

test('compareEntities lists the values of the components both entities have, and marks the ones that differ', () => {
  const { rows } = compareEntities(details, other);

  assert.deepEqual(rows, [
    { component: 'Position', field: 'X', left: '1', right: '1', equal: true },
    { component: 'Position', field: 'Y', left: '2', right: '5', equal: false }
  ]);
});

test('compareEntities names the components only one of them has', () => {
  const { onlyLeft, onlyRight } = compareEntities(details, other);

  assert.deepEqual(onlyLeft, ['Named']);
  assert.deepEqual(onlyRight, ['Health']);
});

test('compareEntities writes the fields of nested structs with dots', () => {
  const nested = (x) => ({ components: [{ name: 'P', value: value('P', 'Struct', '', [value('Vector2', 'Struct', '', [value('X', 'Number', x)])]) }] });
  const { rows } = compareEntities(nested('1'), nested('2'));

  assert.deepEqual(rows, [{ component: 'P', field: 'Vector2.X', left: '1', right: '2', equal: false }]);
});

test('compareEntities of an entity with itself finds no difference', () => {
  const { rows, onlyLeft, onlyRight } = compareEntities(details, details);

  assert.ok(rows.every(row => row.equal));
  assert.deepEqual([onlyLeft, onlyRight], [[], []]);
});

test('compareEntities handles a component without fields', () => {
  const tag = { components: [{ name: 'Tag', value: value('Tag', 'Struct', '{}', []) }] };

  assert.deepEqual(compareEntities(tag, tag).rows, [{ component: 'Tag', field: 'Tag', left: '{}', right: '{}', equal: true }]);
});
