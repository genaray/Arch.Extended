/**
 * Starts the dashboard: wires the store, the shell, the command palette and the views together.
 *
 * Everything the user chose lives in the one object ui. The views never change it directly, they call ctx.set(change), which runs the change and
 * renders again. The poller asks the server for what the open view needs and renders after every round, unless the dashboard is paused.
 */

import { h, replace, replacePreservingFocus } from './lib/dom.js';
import { icon } from './lib/icons.js';
import { DEFAULT_QUERY, emptyBuilder, hashFor, parseHash } from './lib/entities.js';
import { spikeKey, viewAroundSpike } from './lib/spikes.js';
import { clampView, viewAround } from './lib/timeline-model.js';
import { saveFile, toast, copy } from './lib/ui.js';
import { buildReport } from './lib/report.js';
import { createSnapshot, parseSnapshot, snapshotFileName } from './lib/snapshot.js';
import { createCommandPalette } from './lib/palette-dialog.js';
import { cycleTheme, currentChoice, initTheme } from './lib/theme.js';
import { createShell } from './shell.js';
import { createPoller, createStore } from './store.js';
import { VIEWS } from './views/index.js';

/** How much room around a frame the timeline shows when it jumps to it, as a share of the length of the frame on each side. */
const FRAME_VIEW_PADDING = 0.15;

const store = createStore();

// What the user chose. The views change it through ctx.set, which renders again.
const start = parseHash(location.hash);
const ui = {
  view: VIEWS.some(candidate => candidate.id === start.view) ? start.view : VIEWS[0].id,
  paused: false,
  frozen: null,
  recording: null,
  trend: 'time',
  systemDetails: false,
  expandedSystems: new Set(),
  expandedComponents: new Set(),
  timelineTab: 'slow',
  worldTab: 'memory',
  worldMode: 'component',
  phase: 'Update',
  severity: 'all',
  archetypeSort: { key: 'allocated', descending: true },
  componentSort: { key: 'allocated', descending: true },
  threadSort: { key: 'busy', descending: true },
  coreSort: { key: 'busy', descending: true },
  metricsTarget: 'prometheus',
  metricsFilter: '',
  metricsSort: { key: 'name', descending: false },
  expandedMetrics: new Set(),
  timeline: { view: null, presetMs: null, hideIdle: true, groupPools: true, hidden: new Set(), focus: null },
  entities: {
    query: structuredClone(DEFAULT_QUERY),
    builder: emptyBuilder(),
    selected: start.entity,
    live: true,
    closed: new Set(),
    toggled: new Set(),
    watched: new Set(),
    pinned: [],
    mode: 'inspect',
    showEqual: false
  }
};

/**
 * What the views get to work with. It is the only way for a view to change something: it holds the choices of the user (ui), the data of the poller (store)
 * and the actions that need more than one module to work.
 */
const context = {
  ui,
  store,
  goTo: id => { location.hash = id; },
  set(change) {
    change();
    render();
  },
  refresh: () => poller.refreshNow(),

  /** Stops the dashboard on the state a view was drawn from, so that what the user looks at at the moment stays. Does nothing if it is stopped already. */
  freeze(state) {
    if (!ui.paused) {
      ui.paused = true;
      ui.frozen = state;
    }
  },

  /** Stops the dashboard and shows a frame in the timeline, as far as the timeline reaches back. */
  showFrame(state, index) {
    const startUs = state.frames.startUs[index];
    if (startUs === null) {
      toast('This frame is older than the timeline reaches back');
      return;
    }

    context.freeze(state);
    ui.timeline.view = clampView(viewAround(startUs, state.frames.intervalMs[index] * 1000, FRAME_VIEW_PADDING), state.trace.windowMs * 1000);
    ui.timeline.presetMs = null;
    ui.timeline.focus = null;
    context.goTo('timeline');
  },

  /** Stops the dashboard and shows a slow run in the timeline. The run was found in the state, and the state is the one that is frozen. */
  showSpike(state, spike) {
    context.freeze(state);
    ui.timeline.view = clampView(viewAroundSpike(spike), state.trace.windowMs * 1000);
    ui.timeline.presetMs = null;
    ui.timeline.focus = spikeKey(spike);
    context.goTo('timeline');
  },

  /** Changes the filters of the entity list and asks the game again. A new filter starts on the first page. */
  query(change, { keepSkip = false } = {}) {
    change(ui.entities.query);
    if (!keepSkip) {
      ui.entities.query.skip = 0;
    }

    render();
    poller.refreshNow();
  },

  /** Opens the entity list with the entities that have all of these components. */
  showEntities(componentTypes) {
    ui.entities.query = { ...structuredClone(DEFAULT_QUERY), with: [...componentTypes] };
    ui.entities.selected = null;
    context.goTo('entities');
  }
};

const poller = createPoller(store, {
  wants: () => ({
    metrics: ui.view === 'metrics' && !ui.recording,
    entityQuery: ui.view === 'entities' && !ui.recording ? ui.entities.query : null,
    fieldsOf: ui.view === 'entities' ? ui.entities.builder.component : null,
    selected: ui.view === 'entities' && !ui.recording ? ui.entities.selected : null,
    pinned: ui.view === 'entities' && !ui.recording ? ui.entities.pinned : [],
    live: ui.entities.live
  }),
  onUpdate: () => (ui.paused ? renderShell() : render())
});

const palette = createCommandPalette(commands);
const shareItems = [
  { label: 'Save snapshot', hint: 'The current state as a file', run: saveSnapshot },
  { label: 'Open snapshot…', hint: 'Look at a saved state', run: openSnapshot },
  { label: 'Copy report', hint: 'Markdown for a pull request or bug report', run: copyReport }
];
const shell = createShell(VIEWS, { onTogglePause: togglePause, onCycleTheme: cycleTheme, onSearch: palette.open, shareItems });

document.getElementById('app').replaceWith(shell.element);
document.body.append(palette.element);

/** Applies the address to the choices of the user. Returns false if it names no view. */
function applyHash() {
  const { view, entity } = parseHash(location.hash);
  if (!VIEWS.some(candidate => candidate.id === view)) {
    return false;
  }

  ui.view = view;
  if (view === 'entities' && entity) {
    ui.entities.selected = entity;
  }

  return true;
}

/** Keeps the address in line with what is shown, so a link to it opens the same thing. */
function syncHash() {
  const wanted = hashFor(ui.view, ui.entities.selected);
  if (location.hash !== wanted) {
    history.replaceState(null, '', wanted);
  }
}

/** The view that is open. */
function currentView() {
  return VIEWS.find(candidate => candidate.id === ui.view);
}

/** The state the views are drawn from: the frozen one while the dashboard is paused, otherwise the latest. */
function shownState() {
  return ui.paused ? ui.frozen : store.state;
}

/** Saves the state that is shown to a file. */
function saveSnapshot() {
  const state = shownState();
  if (!state) {
    toast('There is nothing to save yet');
    return;
  }

  const now = new Date();
  saveFile(snapshotFileName(now), JSON.stringify(createSnapshot(state, now)));
}

/** Asks for a file and shows the snapshot in it, as if the game was paused at that moment. */
function openSnapshot() {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.json,application/json';
  input.addEventListener('change', async () => {
    const file = input.files[0];
    const result = file ? parseSnapshot(await file.text()) : null;
    if (result?.ok) {
      showSnapshot(result, file.name);
    } else if (result) {
      toast(result.message);
    }
  });
  input.click();
}

/**
 * Shows a saved snapshot as if the game was paused at that moment.
 *
 * @param {{ state: object, savedAt: Date }} snapshot The snapshot that was read.
 * @param {string} name The name of the file, which the banner shows.
 */
function showSnapshot(snapshot, name) {
  ui.paused = true;
  ui.frozen = snapshot.state;
  ui.recording = { name, savedAt: snapshot.savedAt };
  ui.timeline.view = null;
  render();
}

/** Leaves the snapshot and follows the game again. */
function backToLive() {
  ui.recording = null;
  ui.paused = false;
  ui.frozen = null;
  render();
}

/** Copies the report of the state that is shown. */
function copyReport() {
  const state = shownState();
  return state ? copy(buildReport(state)) : toast('There is nothing to report yet');
}

/** Pauses the dashboard on the state that is shown, or resumes it. Leaves a snapshot, which is paused for good. */
function togglePause() {
  if (ui.recording) {
    backToLive();
    return;
  }

  ui.paused = !ui.paused;
  ui.frozen = ui.paused ? store.state : null;

  // A part of the timeline that was zoomed to belongs to the state that was stopped.
  ui.timeline.view = ui.paused ? ui.timeline.view : null;
  render();
}

/** What the command palette offers right now. */
function commands() {
  const state = shownState();
  const entries = VIEWS.map((view, index) => ({ label: `Go to ${view.title}`, hint: String(index + 1), run: () => context.goTo(view.id) }));

  entries.push(
    { label: ui.paused ? 'Resume updates' : 'Pause updates', hint: 'P', run: togglePause },
    { label: 'Switch theme', run: cycleTheme },
    { label: 'Save snapshot', hint: 'Share', run: saveSnapshot },
    { label: 'Open snapshot…', hint: 'Share', run: openSnapshot },
    { label: 'Copy report', hint: 'Share', run: copyReport },
    { label: 'Download the trace for Perfetto', run: () => window.open('/api/trace.json') },
    { label: 'Download the Grafana dashboard', run: () => window.open('/api/grafana-dashboard.json') },
    { label: 'Open the Prometheus metrics', run: () => window.open('/metrics') });

  for (const component of state?.world.componentList ?? []) {
    entries.push({ label: `Show entities with ${component.name}`, hint: 'Entities', run: () => context.showEntities([component.fullName]) });
  }

  return entries;
}

/** Shows the page: updates the address, the shell and the view. */
function render() {
  syncHash();
  renderShell();
  renderView();
}

/** Updates the sidebar, the title and the status, which change even while the dashboard is paused. */
function renderShell() {
  const state = shownState();
  shell.update({
    view: currentView(),
    findings: state?.findings.length ?? 0,
    connected: store.connected,
    paused: ui.paused,
    themeChoice: currentChoice(),
    worldId: state?.world.id ?? null
  });
}

/** Draws the open view from the state that is shown. A view that throws is replaced by a message, so one bug does not take the page down. */
function renderView() {
  const state = shownState();

  if (!state) {
    replace(shell.content, waiting());
    return;
  }

  try {
    replacePreservingFocus(shell.content, ui.recording ? recordingBanner() : null, currentView().render(state, context));
  } catch (error) {
    console.error(error);
    replace(shell.content, h('p', { class: 'empty', role: 'alert' }, `The ${currentView().title} view failed: ${error.message}`));
  }
}

/** Tells that what is shown is a file, not the game, and how to get back. */
function recordingBanner() {
  return h('div', { class: 'banner banner--page', role: 'status' },
    icon('info'),
    h('span', {}, `Showing the snapshot ${ui.recording.name}, saved ${ui.recording.savedAt.toLocaleString()}. Nothing here updates.`),
    h('button', { class: 'btn btn--sm', type: 'button', onClick: backToLive }, 'Back to live'));
}

/** What is shown before the first state arrived. */
function waiting() {
  return h('div', { class: 'waiting' },
    h('img', { class: 'waiting-mark', src: '/brand/arch-mark.png', alt: '' }),
    h('p', { class: 'waiting-title' }, store.connected ? 'Waiting for the game' : 'Looking for the game'),
    h('p', { class: 'muted' }, store.connected
      ? 'The inspector is running, the first state arrives as soon as the game has finished a frame.'
      : 'The dashboard can not reach the game. Is it still running?'));
}

/** Keys: Ctrl+K opens the command palette, 1 to 7 switch the view, P pauses. Typing in a field is left alone. */
function onKeydown(event) {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
    event.preventDefault();
    palette.open();
    return;
  }

  const typing = event.target.matches?.('input, textarea, select, dialog');
  if (typing || event.ctrlKey || event.metaKey || event.altKey) {
    return;
  }

  const index = Number(event.key) - 1;
  if (Number.isInteger(index) && VIEWS[index]) {
    context.goTo(VIEWS[index].id);
  } else if (event.key === 'p') {
    togglePause();
  }
}

window.addEventListener('hashchange', () => {
  applyHash();
  render();
  poller.refreshNow();
});
window.addEventListener('resize', renderView);
document.addEventListener('keydown', onKeydown);

initTheme(render);
poller.start();
