/** The systems: the tree of groups and systems in the order they run, what each costs, allocates and changes, and why it runs when it does. */

import { h } from '../lib/dom.js';
import { ago, bytes, decimal, ms, number } from '../lib/format.js';
import { RECENT_MS } from '../lib/health.js';
import { icon } from '../lib/icons.js';
import { PHASES, explainSchedule, timingIndex, walk } from '../lib/system-tree.js';
import { dataTable, meterCell } from '../lib/table.js';
import { emptyState, note, section, segmented, toggleButton, toggleMember } from '../lib/components.js';

const ALLOCATION_WARNING_BYTES = 1024;
const CHANGES_WARNING = 100;
const SCHEDULE_TITLES = { parallel: 'Runs in parallel', alone: 'Runs alone', sequential: 'Runs in order' };
const KIND_LABELS = { Group: 'group', ParallelGroup: 'parallel group', FixedStepGroup: 'fixed step group' };
const CACHE_LABELS = { L1: 'L1', L2: 'L2', L3: 'L3', Memory: 'RAM' };

/** The columns that answer the first question, what does each system cost. Flagged ones are only shown with the details. The name column is completed by render, which needs the context. */
const COLUMNS = [
  { key: 'name', title: 'System', className: 'nowrap' },
  { key: 'touches', title: 'Touches', className: 'nowrap', detail: true, render: row => (row.isGroup ? null : accessCell(row.node)) },
  { key: 'now', title: 'Now', numeric: true, hint: 'Average time of one run over the last half second', render: row => (row.now === undefined ? '' : ms(row.now)) },
  { key: 'mean', title: 'Mean', numeric: true, hint: 'Average time of one run', render: row => time(row.timing?.meanMs, row.timing) },
  { key: 'p95', title: 'p95', numeric: true, detail: true, hint: 'Nineteen of twenty runs are faster than this', render: row => time(row.timing?.p95Ms) },
  { key: 'max', title: 'Max', numeric: true, detail: true, render: row => time(row.timing?.maxMs) },
  { key: 'alloc', title: 'Allocates', numeric: true, hint: 'Memory a run allocated recently. The garbage collector has to clean it up, and a collection stops the game.', render: allocationCell },
  { key: 'changes', title: 'Changes', numeric: true, hint: 'Entities the system created, destroyed or moved to another archetype per update. Each copies the components of an entity.', render: changesCell },
  { key: 'share', title: 'Time', className: 'fill', hint: 'Mean time compared to the slowest system', render: row => (row.timing ? meterCell(row.timing.meanMs / row.slowest, '') : null) },
  { key: 'perEntity', title: 'Per entity', numeric: true, detail: true, hint: 'Mean time divided by the entities the system works on. Hover for the data processed per second.', render: perEntityCell },
  { key: 'cache', title: 'Cache', detail: true, hint: 'The smallest cache that holds the data the system touches. An estimate.', render: row => (row.insight ? h('span', { class: 'level', 'data-level': row.insight.workingSet }, CACHE_LABELS[row.insight.workingSet]) : null) }
];

/**
 * Renders the view.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  const { ui } = ctx;
  const rows = systemRows(state, ui.phase);

  return h('div', { class: 'view-stack' },
    section(
      {
        title: 'Systems',
        hint: 'In the order they run. Systems of a parallel group that declare what they touch run at the same time.',
        actions: [
          toggleButton({ pressed: ui.systemDetails, onClick: () => ctx.set(() => { ui.systemDetails = !ui.systemDetails; }) }, 'Details'),
          segmented({ label: 'Phase', options: PHASES.map(phase => ({ value: phase, label: phase })), value: ui.phase, onChange: phase => ctx.set(() => { ui.phase = phase; }) })
        ],
        flush: true
      },
      rows.length === 0
        ? emptyState('No systems are observed.', 'cpu')
        : dataTable({
            label: 'Systems',
            columns: COLUMNS.filter(column => ui.systemDetails || !column.detail).map(column => (column.key === 'name' ? { ...column, render: row => nameCell(row, ctx) } : column)),
            rows,
            rowDetail: row => (ui.expandedSystems.has(row.node.name) ? systemDetail(row, state, ctx) : null),
            rowClass: row => [row.isGroup ? 'is-group' : '', row.node.enabled ? '' : 'is-disabled'].join(' ').trim() || null
          })));
}

/**
 * One row per group and system, in the order they run, with everything the columns need: the timing of the phase, the insight, the latest figures.
 *
 * @param {object} state The state of the server.
 * @param {string} phase The phase whose timings are shown.
 * @returns {object[]} The rows.
 */
function systemRows(state, phase) {
  const timings = timingIndex(state);
  const insights = new Map(state.systems.insights.map(insight => [insight.name, insight]));
  const nodes = [...walk(state.systems.roots)];
  const slowest = Math.max(...nodes.map(({ node }) => timings.get(`${node.name}|${phase}`)?.meanMs ?? 0), Number.EPSILON);
  const recent = new Map(state.history.systems.map(series => [series.name, series.values.at(-1)]));
  const recentAllocation = new Map(state.history.systemAllocations.map(series => [series.name, series.values.at(-1)]));

  return nodes.map(({ node, depth, parent }) => ({
    node,
    depth,
    parent,
    siblings: parent?.children ?? [],
    now: recent.get(node.name),
    allocatedNow: recentAllocation.get(node.name),
    isGroup: node.kind !== 'System',
    timing: timings.get(`${node.name}|${phase}`),
    insight: insights.get(node.name),
    slowest
  }));
}

/** The name, what kind of group it is, and anything worth knowing about how it takes part in the update. A system can be opened to see why it runs when it does. */
function nameCell(row, ctx) {
  const { node } = row;
  const open = ctx.ui.expandedSystems.has(node.name);
  const toggle = () => ctx.set(() => toggleMember(ctx.ui.expandedSystems, node.name));

  return h('span', { class: 'cell-name', style: { paddingLeft: `${row.depth * 1.25}rem` } },
    row.isGroup
      ? node.name
      : h('button', { class: 'name-toggle', type: 'button', 'aria-expanded': String(open), 'data-focus-key': `system-${node.name}`, onClick: toggle }, icon('chevron-down'), node.name),
    row.isGroup ? h('span', { class: 'muted kind' }, KIND_LABELS[node.kind]) : null,
    node.enabled ? null : h('span', { class: 'kind' }, note('muted', null, 'Disabled')),
    node.blocksParallelism ? h('span', { class: 'kind' }, note('warn', 'warning', 'Runs alone', 'It does not say what it touches, or is exclusive, so nothing runs next to it')) : null,
    !row.isGroup && !node.declared && !node.blocksParallelism ? h('span', { class: 'kind' }, note('muted', null, 'Touches unknown')) : null);
}

/**
 * What a system declared to read and write, writes first.
 *
 * @param {object} node The system.
 * @returns {HTMLElement|null} The cell content, nothing if the system did not declare it.
 */
function accessCell(node) {
  if (!node.declared) {
    return null;
  }

  const writes = new Set(node.writes);
  const entry = (mode, name) => h('span', { class: 'access' },
    h('abbr', { 'data-mode': mode, title: mode === 'write' ? 'Writes' : 'Reads' }, mode === 'write' ? 'W' : 'R'),
    name);

  return h('span', {},
    node.writes.map(name => entry('write', name)),
    node.reads.filter(name => !writes.has(name)).map(name => entry('read', name)));
}

/**
 * A time in milliseconds, with how many runs it is the average of on hover.
 *
 * @param {number|undefined} value The time, nothing if the system did not run.
 * @param {object} [timing] The timing of the system.
 * @returns {string|HTMLElement} The cell content.
 */
function time(value, timing) {
  return value === undefined ? '' : h('span', { title: timing ? `Average of ${number(timing.count)} runs` : undefined }, ms(value));
}


/** Recent bytes per run. Nothing is good news and says so quietly, an amount that adds up over a frame stands out. */
function allocationCell(row) {
  const allocation = row.timing?.allocation;
  if (!allocation) {
    return '';
  }

  const value = row.allocatedNow ?? allocation.meanBytes;
  const details = `Average ${bytes(allocation.meanBytes)}, at most ${bytes(allocation.maxBytes)} in one run. The garbage collector ran during ${number(allocation.runsWithCollection)} of ${number(allocation.runs)} runs.`;

  return amount(value, ALLOCATION_WARNING_BYTES, bytes(value), details);
}

/** Entities changed per run. Nothing is good news and says so quietly. */
function changesCell(row) {
  const changes = row.timing?.changes;
  if (!changes) {
    return '';
  }

  const title = `${number(changes.total)} entities created, destroyed or moved since the system was first measured`;
  return amount(changes.meanPerRun, CHANGES_WARNING, number(changes.meanPerRun), title);
}

/** The time per entity, with the data rate on hover. */
function perEntityCell(row) {
  if (!row.insight) {
    return '';
  }

  return h('span', { title: `${decimal(row.insight.gbPerSecond)} GB/s of data processed` }, `${decimal(row.insight.nsPerEntity, 1)} ns`);
}

/** What lies behind a system: when it runs and why, and how it stuttered lately. */
function systemDetail(row, state, ctx) {
  const schedule = explainSchedule(row.node, row.parent, row.siblings);
  const now = Date.parse(state.capturedAt);
  const slow = state.systems.spikes.filter(spike => spike.name === row.node.name && now - spike.at <= RECENT_MS);
  const worst = slow.reduce((worstSoFar, spike) => (!worstSoFar || spike.durationMs > worstSoFar.durationMs ? spike : worstSoFar), null);

  return h('div', { class: 'system-detail' },
    h('div', { class: 'system-detail-block' },
      h('h3', {}, SCHEDULE_TITLES[schedule.mode]),
      h('ul', {}, schedule.reasons.map(reason => h('li', {}, reason)))),
    h('div', { class: 'system-detail-block' },
      h('h3', {}, 'Slow runs'),
      worst === null
        ? h('p', { class: 'faint' }, 'None in the last minute.')
        : h('p', {}, `${slow.length === 1 ? 'One' : slow.length} in the last minute, the worst took ${ms(worst.durationMs)} (${ago(now - worst.at)}).`,
            worst.startUs === null ? null : h('button', { class: 'btn btn--quiet btn--sm', type: 'button', onClick: () => ctx.showSpike(state, worst) }, icon('timeline'), 'Show in the timeline'))));
}

/** A figure per run. Nothing is good news and says so quietly, an amount that reaches the warning level stands out. */
function amount(value, warnAt, text, title) {
  return h('span', { class: value >= warnAt ? 'alloc is-high' : value === 0 ? 'alloc faint' : 'alloc', title }, text);
}
