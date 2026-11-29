/** The runs of systems that were far slower than usual, and what probably made them slow. */

import { h } from '../lib/dom.js';
import { ago, decimal, ms, number } from '../lib/format.js';
import { icon } from '../lib/icons.js';
import { spikeCause } from '../lib/spikes.js';
import { badge, dataTable, emptyState } from '../lib/ui.js';

const CAUSE_TONES = { gc: 'danger', allocation: 'warn', unknown: undefined };

/**
 * A table of the slowest recent runs, the latest first. Every run can be shown in the timeline as long as the timeline reaches back that far.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard.
 * @param {object} [options]
 * @param {number} [options.limit=Infinity] How many runs to show at most.
 * @returns {HTMLElement} The table or a message if there was no slow run.
 */
export function spikeTable(state, ctx, { limit = Infinity } = {}) {
  const spikes = state.systems.spikes.slice(0, limit);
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
