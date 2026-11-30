/**
 * The timeline: what ran on which thread and core, drawn as one picture you can zoom and move in, with the slow runs, the threads and the cores below it.
 * The picture itself is in timeline-interaction.js (pointer and keyboard) and timeline-paint.js (painting).
 */

import { h } from '../lib/dom.js';
import { ago, decimal, ms, number, percent } from '../lib/format.js';
import { spikeCause, spikeKey } from '../lib/health.js';
import { icon } from '../lib/icons.js';
import { buildLanes, systemOf } from '../lib/timeline-lanes.js';
import { duration, effectiveView, panView, zoomView } from '../lib/timeline-zoom.js';
import { dataTable, meterCell } from '../lib/table.js';
import { vizVar } from '../lib/theme.js';
import { badge, downloadLink, emptyState, section, segmented, tabs, toggleButton, toggleMember } from '../lib/components.js';
import { timelineCanvas } from './timeline-interaction.js';

const ZOOM_BUTTON_STEP = 0.5;
const PRESETS = [
  { value: 'all', label: 'All' },
  { value: 500, label: '500 ms' },
  { value: 100, label: '100 ms' },
  { value: 20, label: '20 ms' }
];

/** The columns that threads and cores have in common: how long they were busy, how much of the window that is, and how many spans ran on them. */
const BUSY_COLUMN = { key: 'busy', title: 'Busy', numeric: true, value: row => row.busyMs, render: row => ms(row.busyMs) };
const UTILIZATION_COLUMN = { key: 'utilization', title: 'Utilization', className: 'fill', value: row => row.utilization, render: row => meterCell(row.utilization, percent(row.utilization)) };
const SPANS_COLUMN = { key: 'spans', title: 'Spans', numeric: true, value: row => row.events, render: row => number(row.events) };

const THREAD_COLUMNS = [
  { key: 'name', title: 'Thread', value: row => row.name, render: row => h('span', { class: 'cell-name' }, row.name) },
  BUSY_COLUMN,
  UTILIZATION_COLUMN,
  SPANS_COLUMN,
  { key: 'cores', title: 'Cores', numeric: true, hint: 'On how many different cores the thread was seen', value: row => row.cores, render: row => row.cores },
  { key: 'moves', title: 'Moves', numeric: true, hint: 'How often consecutive spans were on different cores', value: row => row.migrations, render: row => row.migrations }
];

const CORE_COLUMNS = [
  { key: 'core', title: 'Core', value: row => row.core, render: row => h('span', { class: 'cell-name' }, `Core ${row.core}`) },
  BUSY_COLUMN,
  UTILIZATION_COLUMN,
  SPANS_COLUMN
];

const DETAILS = {
  slow: { title: 'Slow runs', hint: 'A run is slow when it takes at least three times its median and half a millisecond longer.' },
  threads: { title: 'Threads', hint: 'How busy each thread was in the window of the timeline.' },
  cores: { title: 'Cores', hint: 'How busy each processor core was.' }
};

const CAUSE_TONES = { gc: 'danger', allocation: 'warn', unknown: undefined };

/**
 * Renders the view.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  return h('div', { class: 'view-stack' }, timelinePanel(state, ctx), detailsPanel(state, ctx));
}

/**
 * The panel with the picture, its toolbar and the switches for the systems in it.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function timelinePanel(state, ctx) {
  const { trace } = state;
  const choice = ctx.ui.timeline;
  const windowUs = Math.max(trace.windowMs * 1000, 1);
  const view = effectiveView(choice, windowUs);
  const seconds = decimal(trace.windowMs / 1000, 1);

  return section(
    {
      title: 'What ran where',
      hint: `The last ${seconds} seconds. Drag to move, double-click to zoom in. Zooming pauses the dashboard.`,
      actions: downloadLink('/api/trace.json', 'arch-trace.json', 'Open in Perfetto'),
      flush: true
    },
    trace.spans.length === 0
      ? emptyState('Nothing was traced in this window.', 'timeline')
      : [toolbar(state, ctx, view, windowUs), canvas(state, ctx, view, windowUs), systemSwitches(trace, choice, ctx)]);
}

/**
 * The buttons above the picture: the part of the window to show, zoom, reset, and the switches for pools and idle threads.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @param {{ startUs: number, endUs: number }} view The part of the window that is shown.
 * @param {number} windowUs The length of the window.
 * @returns {HTMLElement} The toolbar.
 */
function toolbar(state, ctx, view, windowUs) {
  const choice = ctx.ui.timeline;
  const zoomed = choice.view !== null;
  const middleUs = (view.startUs + view.endUs) / 2;
  const options = zoomed ? [...PRESETS, { value: 'custom', label: 'Custom' }] : PRESETS;

  return h('div', { class: 'timeline-toolbar' },
    segmented({
      label: 'Shown part',
      options,
      value: zoomed ? 'custom' : choice.presetMs ?? 'all',
      onChange: value => {
        if (value !== 'custom') {
          ctx.set(() => { choice.view = null; choice.focus = null; choice.presetMs = value === 'all' ? null : value; });
        }
      }
    }),
    h('div', { class: 'toolbar-group' },
      iconButton('Zoom out', 'minus', () => look(state, ctx, () => showView(choice, zoomView(view, middleUs, 1 / ZOOM_BUTTON_STEP, windowUs)))),
      iconButton('Zoom in', 'plus', () => look(state, ctx, () => showView(choice, zoomView(view, middleUs, ZOOM_BUTTON_STEP, windowUs)))),
      h('button', { class: 'btn btn--quiet btn--sm', type: 'button', disabled: !zoomed && !choice.focus, onClick: () => ctx.set(() => resetView(choice)) }, 'Reset')),
    h('span', { class: 'toolbar-status faint' }, `${duration(view.endUs - view.startUs)} of ${duration(windowUs)}`),
    h('span', { class: 'spacer' }),
    toggleButton({
      pressed: choice.groupPools,
      title: 'Show the threads of a pool, such as the workers of the job scheduler, as one lane',
      onClick: () => ctx.set(() => { choice.groupPools = !choice.groupPools; })
    }, 'Group workers'),
    toggleButton({
      pressed: choice.hideIdle,
      title: 'Leave out the threads that did nothing in the part that is shown',
      onClick: () => ctx.set(() => { choice.hideIdle = !choice.hideIdle; })
    }, 'Hide idle threads'));
}

/**
 * A small button with an icon only.
 *
 * @param {string} label What the button does, for screen readers and as tooltip.
 * @param {string} iconName The icon.
 * @param {() => void} onClick Called when the button is pressed.
 * @returns {HTMLElement} The button.
 */
function iconButton(label, iconName, onClick) {
  return h('button', { class: 'btn btn--quiet btn--icon btn--sm', type: 'button', 'aria-label': label, title: label, onClick }, icon(iconName));
}

/**
 * The picture of the timeline, with the handlers that let the user zoom and move.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @param {{ startUs: number, endUs: number }} view The part of the window that is shown.
 * @param {number} windowUs The length of the window.
 * @returns {HTMLElement} The picture.
 */
function canvas(state, ctx, view, windowUs) {
  const { trace } = state;
  const choice = ctx.ui.timeline;
  const model = {
    lanes: buildLanes(trace, { view, hideIdle: choice.hideIdle, hiddenSystems: choice.hidden, groupPools: choice.groupPools }),
    view,
    windowUs,
    spikes: state.systems.spikes
      .filter(spike => spike.startUs !== null)
      .map(spike => ({ ...spike, focused: choice.focus === spikeKey(spike) })),
    utilization: new Map(trace.threads.map(thread => [thread.id, thread.utilization])),
    threadNames: new Map(trace.threads.map(thread => [thread.id, thread.name]))
  };

  return timelineCanvas(model, {
    onZoom: (focusUs, factor) => look(state, ctx, () => showView(choice, zoomView(view, focusUs, factor, windowUs))),
    onPan: deltaUs => look(state, ctx, () => showView(choice, panView(view, deltaUs, windowUs))),
    onReset: () => ctx.set(() => resetView(choice))
  });
}

/**
 * Changes what is shown by hand. The picture must not move on while the user looks at it, so the dashboard is paused first.
 *
 * @param {object} state The state of the server that is shown.
 * @param {object} ctx The context of the dashboard.
 * @param {() => void} change Changes the choices of the user.
 */
function look(state, ctx, change) {
  ctx.freeze(state);
  ctx.set(change);
}

/** Shows a part of the window that the user moved to, which replaces the preset they chose before. */
function showView(choice, view) {
  choice.view = view;
  choice.presetMs = null;
}

/** Shows the whole window again and forgets the slow run the user came for. */
function resetView(choice) {
  choice.view = null;
  choice.presetMs = null;
  choice.focus = null;
}

/** The systems in the picture, each a switch: a system that is switched off is left out, so the others are easier to see. */
function systemSwitches(trace, choice, ctx) {
  const names = [...new Set(trace.spans.map(span => systemOf(span.name)))].sort();

  return h('ul', { class: 'legend legend--switches', 'aria-label': 'Systems in the timeline' }, names.map(name => {
    const hidden = choice.hidden.has(name);
    return h('li', {},
      h('button', {
        class: 'legend-chip',
        type: 'button',
        'aria-pressed': String(!hidden),
        'data-focus-key': `legend-${name}`,
        onClick: () => ctx.set(() => toggleMember(choice.hidden, name))
      }, h('span', { class: 'swatch', style: { background: vizVar(name) } }), name));
  }));
}


// ---- Below the picture ------------------------------------------------------------------------

/** What lies behind the picture: the slow runs, and how the work spread over threads and cores. One panel, one part at a time. */
function detailsPanel(state, ctx) {
  const { trace } = state;
  const { ui } = ctx;
  const spikes = state.systems.spikes.length;
  const shown = ui.timelineTab === 'cores' && trace.cores.length === 0 ? 'threads' : ui.timelineTab;

  const options = [
    { value: 'slow', label: 'Slow runs', count: spikes },
    { value: 'threads', label: 'Threads', count: trace.threads.length },
    ...(trace.cores.length > 0 ? [{ value: 'cores', label: 'Cores', count: trace.cores.length }] : [])
  ];

  return section(
    {
      title: DETAILS[shown].title,
      hint: DETAILS[shown].hint,
      actions: tabs({ label: 'Details', options, value: shown, onChange: value => ctx.set(() => { ui.timelineTab = value; }) }),
      flush: true
    },
    shown === 'threads' ? [workSummary(trace), dataTable({ label: 'Threads', columns: THREAD_COLUMNS, rows: trace.threads, sort: ui.threadSort, onSort: sort => ctx.set(() => { ui.threadSort = sort; }) })] : null,
    shown === 'cores' ? dataTable({ label: 'Cores', columns: CORE_COLUMNS, rows: trace.cores, sort: ui.coreSort, onSort: sort => ctx.set(() => { ui.coreSort = sort; }) }) : null,
    shown === 'slow' ? spikeTable(state, ctx) : null);
}

/** The figures that describe how well the work was spread, in one line. */
function workSummary(trace) {
  const fact = (label, value) => h('span', { class: 'summary-fact' }, h('span', { class: 'faint' }, label), h('strong', {}, value));

  return h('div', { class: 'summary-line' },
    fact('Parallelism', `${decimal(trace.parallelism)} threads busy on average`),
    fact('Load imbalance', `${decimal(trace.loadImbalance)} (1 is even)`),
    fact('Work', ms(trace.totalWorkMs)));
}

/**
 * A table of the slowest recent runs, the latest first. Every run can be shown in the timeline as long as the timeline reaches back that far.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The table or a message if there was no slow run.
 */
function spikeTable(state, ctx) {
  const { spikes } = state.systems;
  const now = Date.parse(state.capturedAt);

  const columns = [
    { key: 'when', title: 'When', className: 'nowrap faint', render: spike => ago(now - spike.at) },
    { key: 'name', title: 'System', className: 'nowrap', render: spike => h('span', { class: 'cell-name' }, spike.name) },
    { key: 'duration', title: 'Took', numeric: true, render: spike => h('strong', {}, ms(spike.durationMs)) },
    { key: 'usual', title: 'Usually', numeric: true, hint: 'The median run of the system', render: usual },
    { key: 'cause', title: 'Likely cause', className: 'nowrap', render: cause },
    { key: 'show', title: '', numeric: true, render: spike => showButton(state, ctx, spike) }
  ];

  return spikes.length === 0
    ? emptyState('No run was slower than usual so far.', 'check')
    : dataTable({ label: 'Slow runs', columns, rows: spikes });
}

/** The usual duration of the system and how many times longer the run took. */
function usual(spike) {
  const factor = spike.factor >= 100 ? number(spike.factor) : decimal(spike.factor, 1);
  return h('span', {}, ms(spike.typicalMs), h('span', { class: 'faint' }, ` ×${factor}`));
}

/** The likely cause as a badge, or plain text if it is not known. */
function cause(spike) {
  const { kind, label } = spikeCause(spike);
  return kind === 'unknown' ? h('span', { class: 'faint' }, label) : badge(label, CAUSE_TONES[kind]);
}

/**
 * The button that shows the run in the timeline, disabled once the timeline does not reach back to it.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @param {object} spike The slow run.
 * @returns {HTMLElement} The button.
 */
function showButton(state, ctx, spike) {
  const reachable = spike.startUs !== null;
  const label = reachable ? 'Pause and zoom the timeline to this run' : 'The timeline does not reach back that far anymore';

  return h('button', {
    class: 'btn btn--quiet btn--sm',
    type: 'button',
    disabled: !reachable,
    title: label,
    onClick: () => ctx.showSpike(state, spike)
  }, icon('timeline'), 'Timeline');
}
