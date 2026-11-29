/** The overview: the key figures, the large chart of how the game changed over the last minutes, and what needs a look. */

import { h } from '../lib/dom.js';
import { icon } from '../lib/icons.js';
import { attentionItems } from '../lib/attention.js';
import { timeChart } from '../lib/charts.js';
import { frameChart } from '../lib/frame-chart.js';
import { FRAME_BUDGET_MS, describeFrames, frameStats } from '../lib/frames.js';
import { describeGc, summarizeGc } from '../lib/gc.js';
import { bytes, ms, number, percent, plural } from '../lib/format.js';
import { vizVar } from '../lib/palette.js';
import { emptyState, kpi, section, tabs } from '../lib/ui.js';

const SHOWN_ATTENTION = 5;
const CHART_HEIGHT = 260;

/** What the large chart can show. Each one is a way to look at how the game changed over the last minutes. */
const TRENDS = [
  { value: 'time', label: 'Time', hint: 'What every system took per update, added up. The dashed line is one frame at 60 fps.' },
  { value: 'allocations', label: 'Allocations', hint: 'What every system allocated per update. Every collection stops the game.' },
  { value: 'entities', label: 'Entities', hint: 'How many entities the world holds.' },
  { value: 'changes', label: 'Changes', hint: 'Entities created, destroyed or moved to another archetype per second.' },
  { value: 'frames', label: 'Frames', hint: 'One bar per frame: colored is what your systems did, grey is the rest. Click one to open it in the timeline.' },
  { value: 'gc', label: 'GC', hint: 'The managed heap, and what the garbage collector did.' }
];

/**
 * Renders the view.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  const { world, history } = state;
  const last = values => values.at(-1) ?? 0;
  const allocations = totalAllocations(history);

  return h('div', { class: 'view-stack' },
    h('div', { class: 'cards' },
      kpi({ label: 'Entities', value: number(world.entities), detail: `${plural(world.archetypes, 'archetype')}, ${bytes(world.allocatedBytes)}`, trend: history.entities }),
      kpi({ label: 'System time', value: ms(last(history.systemMs)), detail: `${percent(last(history.systemMs) / FRAME_BUDGET_MS)} of a 60 fps frame`, trend: history.systemMs }),
      kpi({ label: 'Allocated per update', value: bytes(last(allocations)), detail: 'by all systems', trend: allocations }),
      kpi({ label: 'Structural changes', value: `${number(world.changesPerSecond)}/s`, detail: `${number(world.structuralChanges)} so far`, trend: history.changesPerSecond })),
    h('div', { class: 'grid-main' },
      trendPanel(state, ctx),
      attentionPanel(state, ctx)));
}

/**
 * What all systems allocated per update, at every sample of the history.
 *
 * @param {object} history The history of the state.
 * @returns {number[]} The bytes per sample.
 */
function totalAllocations(history) {
  return history.times.map((_, index) => history.systemAllocations.reduce((sum, series) => sum + series.values[index], 0));
}

// ---- The large chart --------------------------------------------------------------------------

/**
 * The panel with the large chart and the tabs that choose what it shows.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function trendPanel(state, ctx) {
  const { ui } = ctx;
  const trend = TRENDS.find(candidate => candidate.value === ui.trend) ?? TRENDS[0];

  return section(
    { title: 'Trends', hint: trend.hint, actions: tabsOf(ui, ctx) },
    trendChart(trend.value, state, ctx));
}

function tabsOf(ui, ctx) {
  return tabs({
    label: 'Trend',
    options: TRENDS.map(({ value, label }) => ({ value, label })),
    value: ui.trend,
    onChange: value => ctx.set(() => { ui.trend = value; })
  });
}

/**
 * The chart of one kind of trend.
 *
 * @param {string} kind The value of one of the TRENDS.
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The chart with what belongs to it.
 */
function trendChart(kind, state, ctx) {
  const { history } = state;

  switch (kind) {
    case 'frames':
      return framesChart(state, ctx);
    case 'gc':
      return gcChart(history);
    case 'allocations':
      return stackedChart(history, history.systemAllocations.filter(item => item.values.some(value => value > 0)), bytes, 'No system allocates memory. That is the best case.');
    case 'entities':
      return timeChart({ times: history.times, series: [{ name: 'Entities', values: history.entities }], format: number, height: CHART_HEIGHT, label: 'Entities over time' });
    case 'changes':
      return timeChart({ times: history.times, series: [{ name: 'Changes per second', values: history.changesPerSecond }], format: number, height: CHART_HEIGHT, label: 'Structural changes over time' });
    default:
      return stackedChart(history, history.systems, ms, 'No system has run yet.', { value: FRAME_BUDGET_MS, label: '16.7 ms' });
  }
}

/** The chart of the latest frames with the names of the systems and a sentence about how they went. */
function framesChart(state, ctx) {
  const { frames } = state;
  const stats = frameStats(frames.intervalMs);

  return h('div', {},
    frameChart(frames, { height: CHART_HEIGHT, onSelect: index => ctx.showFrame(state, index) }),
    frames.systems.length === 0 ? null : legendBelow(frames.systems),
    h('p', { class: 'chart-caption' }, describeFrames(stats)));
}

/** The chart of the size of the heap with a sentence about what the garbage collector did. */
function gcChart(history) {
  return h('div', {},
    timeChart({ times: history.times, series: [{ name: 'Heap', values: history.heapBytes }], format: bytes, height: CHART_HEIGHT, label: 'Size of the managed heap over time' }),
    h('p', { class: 'chart-caption' }, describeGc(summarizeGc(history))));
}

/** One band per system, with the names below, so the colors can be read. */
function stackedChart(history, series, format, emptyText, marker) {
  if (series.length === 0) {
    return emptyState(emptyText, 'check');
  }

  return h('div', {},
    timeChart({ times: history.times, series, stacked: true, format, marker, height: CHART_HEIGHT, label: 'What the systems did per update' }),
    legendBelow(series));
}

/** The names of the series of a chart, each next to its color. */
function legendBelow(series) {
  return h('ul', { class: 'legend legend--below' }, series.map(item =>
    h('li', { class: 'legend-item' }, h('span', { class: 'swatch', style: { background: vizVar(item.name) } }), item.name)));
}

// ---- What needs a look ------------------------------------------------------------------------

/**
 * The panel with the short list of what needs a look.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The panel.
 */
function attentionPanel(state, ctx) {
  const items = attentionItems(state, SHOWN_ATTENTION);

  return section(
    { title: 'Needs attention', hint: items.length === 0 ? undefined : 'The findings of the advisors and systems that had slow runs lately.', flush: true },
    items.length === 0
      ? emptyState('Nothing to report. The advisors found nothing and no system had slow runs.', 'check')
      : h('ul', { class: 'attention' }, items.map(item => attentionLine(item, state, ctx))),
    h('div', { class: 'panel-footer' },
      linkButton('All findings', () => ctx.goTo('findings')),
      linkButton('Slow runs', () => ctx.goTo('timeline'))));
}

/**
 * One entry of the list. A click leads to the slow run in the timeline if there is one that it still reaches, else to the page that tells more.
 *
 * @param {object} item The item, see attentionItems.
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The list item.
 */
function attentionLine(item, state, ctx) {
  const open = item.spike && item.spike.startUs !== null ? () => ctx.showSpike(state, item.spike) : () => ctx.goTo(item.kind === 'spikes' ? 'timeline' : 'findings');

  return h('li', {},
    h('button', { class: 'attention-item', type: 'button', onClick: open },
      h('span', { class: 'finding-icon', 'data-severity': item.tone === 'warn' ? 'warning' : 'info' }, icon(item.tone === 'warn' ? 'warning' : 'info')),
      h('span', { class: 'attention-text' }, item.kind === 'spikes' ? h('strong', {}, item.title) : null, item.text),
      icon('chevron-right')));
}

function linkButton(label, onClick) {
  return h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick }, label, icon('chevron-right'));
}
