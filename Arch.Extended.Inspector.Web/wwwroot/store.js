/** What the server told us. Nothing in here knows about the page: the poller asks, the views read. */

import { CHANGE_MARK_MS, appendHistory, changedPaths, entitiesUrl, entityKey, entityUrl, flatten, numericValues, queryKey } from './lib/entity-queries.js';

const STATE_INTERVAL_MS = 500;
const METRICS_INTERVAL_MS = 2000;
const ENTITIES_INTERVAL_MS = 2000;

/**
 * Creates the store: everything the poller learned, which the views read.
 * state is the latest state, metrics the latest metrics, connected whether the last request worked, entities the page of the list, fields the fields of a component by name,
 * pinned the entities of the comparison by key and entity the selected one with what is known about its changes.
 *
 * @returns {object} An empty store.
 */
export function createStore() {
  return {
    state: null,
    metrics: null,
    connected: false,
    entities: { page: null, error: null, key: null },
    fields: new Map(),
    pinned: new Map(),
    entity: { key: null, details: null, status: 'idle', error: null, flat: null, changes: new Map(), history: new Map() }
  };
}

/**
 * Asks the server for what the open view needs, again and again.
 *
 * @param {object} store The store to fill.
 * @param {object} options
 * @param {() => { metrics: boolean, entityQuery: object|null, fieldsOf: string|null, selected: { id: number, version: number }|null, pinned: { id: number, version: number }[], live: boolean }} options.wants
 *   Says what is needed right now: the metrics, the entities of a query, the fields of a component, the selected entity, the pinned entities,
 *   and whether entities are read again and again (live) or only once.
 * @param {() => void} options.onUpdate Called after every round.
 * @returns {{ start: () => void, refreshNow: () => void }} start begins polling, refreshNow asks again at once, for example after the user changed a filter.
 */
export function createPoller(store, { wants, onUpdate }) {
  const askedAt = { metrics: 0, entities: 0 };
  let timer = null;
  let running = false;
  let again = false;

  const due = (name, interval) => Date.now() - askedAt[name] >= interval;

  async function round() {
    try {
      const state = await getJson('/api/state');
      store.connected = true;
      if (state.ready) {
        store.state = state;
      }
    } catch {
      store.connected = false;
      return;
    }

    const want = wants();
    if (want.metrics && due('metrics', METRICS_INTERVAL_MS)) {
      askedAt.metrics = Date.now();
      store.metrics = await getJson('/api/metrics').catch(() => store.metrics);
    }

    if (want.entityQuery) {
      await refreshEntities(want.entityQuery);
    }

    if (want.fieldsOf && !store.fields.has(want.fieldsOf)) {
      await refreshFields(want.fieldsOf);
    }

    if (want.selected) {
      await refreshEntity(want.selected, want.live);
    }

    await refreshPinned(want.pinned, want.live);
  }

  async function refreshEntities(query) {
    const key = queryKey(query);
    if (key === store.entities.key && !due('entities', ENTITIES_INTERVAL_MS)) {
      return;
    }

    askedAt.entities = Date.now();
    const answer = await getJson(entitiesUrl(query), true);
    store.entities = answer.ok
      ? { page: answer.body, error: null, key }
      : { page: store.entities.key === key ? store.entities.page : null, error: answer.message, key };
  }

  /** The fields of a component never change while the game runs, so they are asked for once. */
  async function refreshFields(component) {
    store.fields.set(component, { status: 'loading' });
    const answer = await getJson(`/api/fields?component=${encodeURIComponent(component)}`, true);
    store.fields.set(component, answer.ok ? { status: 'ok', fields: answer.body } : { status: 'error', message: answer.message });
  }

  async function refreshEntity(selected, live) {
    const key = entityKey(selected.id, selected.version);
    const isNew = store.entity.key !== key;
    if (isNew) {
      store.entity = { key, details: null, status: 'loading', error: null, flat: null, changes: new Map(), history: new Map() };
    } else if (!live || store.entity.status === 'gone') {
      // A destroyed entity does not come back: its id may be reused, but then with another version.
      return;
    }

    const answer = await getJson(entityUrl(selected.id, selected.version), true);
    const entity = store.entity;

    if (answer.ok) {
      markChanges(entity, answer.body);
      appendHistory(entity.history, numericValues(answer.body));
      entity.details = answer.body;
      entity.status = 'ok';
      entity.error = null;
    } else if (answer.status === 404) {
      entity.status = 'gone';
    } else {
      entity.status = 'error';
      entity.error = answer.message;
    }
  }

  /** Keeps the entities that are pinned for a comparison up to date, and forgets the ones that were unpinned. */
  async function refreshPinned(pinned, live) {
    const keys = new Set(pinned.map(entity => entityKey(entity.id, entity.version)));
    for (const key of store.pinned.keys()) {
      if (!keys.has(key)) {
        store.pinned.delete(key);
      }
    }

    for (const entity of pinned) {
      const key = entityKey(entity.id, entity.version);
      const known = store.pinned.get(key);
      if (known && (!live || known.status === 'gone')) {
        continue;
      }

      const answer = await getJson(entityUrl(entity.id, entity.version), true);
      store.pinned.set(key, answer.ok
        ? { details: answer.body, status: 'ok' }
        : { details: known?.details ?? null, status: answer.status === 404 ? 'gone' : 'error' });
    }
  }

  /** Remembers when a value changed, and forgets the marks that are old by now. */
  function markChanges(entity, details) {
    const flat = flatten(details);
    const now = Date.now();

    if (entity.flat) {
      for (const path of changedPaths(entity.flat, flat)) {
        entity.changes.set(path, now);
      }
    }

    for (const [path, at] of entity.changes) {
      if (now - at > CHANGE_MARK_MS) {
        entity.changes.delete(path);
      }
    }

    entity.flat = flat;
  }

  async function run() {
    clearTimeout(timer);
    if (running) {
      again = true;
      return;
    }

    running = true;
    try {
      await round();
    } finally {
      running = false;
    }

    onUpdate();
    if (again) {
      again = false;
      run();
    } else {
      timer = setTimeout(run, STATE_INTERVAL_MS);
    }
  }

  return {
    start: run,
    refreshNow() {
      askedAt.entities = 0;
      askedAt.metrics = 0;
      run();
    }
  };
}

/**
 * Reads json. With asResult, an answer that is not ok is not thrown but described.
 * The message is what the server said, or what went wrong on the way.
 * The cache mode is left at its default on purpose: the server answers with no-cache, so the browser asks again every time,
 * and with the ETag of /api/state it gets a 304 and reuses its copy while the state did not change.
 *
 * @param {string} url The address.
 * @param {boolean} [asResult=false] Whether to describe failures instead of throwing them.
 * @returns {Promise<*>} The parsed body, or with asResult { ok, status, body, message }.
 */
async function getJson(url, asResult = false) {
  let response;
  try {
    response = await fetch(url);
  } catch (error) {
    if (asResult) {
      return { ok: false, status: 0, message: 'The dashboard can not reach the game.' };
    }

    throw error;
  }

  const body = await response.json().catch(() => null);
  if (!asResult) {
    if (!response.ok) {
      throw new Error(`${url} answered ${response.status}`);
    }

    return body;
  }

  return { ok: response.ok, status: response.status, body, message: body?.error ?? `The server answered ${response.status}.` };
}
