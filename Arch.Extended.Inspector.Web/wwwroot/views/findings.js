/** The findings: everything the advisors noticed about the world and the systems, with what to do about it. */

import { h } from '../lib/dom.js';
import { icon } from '../lib/icons.js';
import { emptyState, section, segmented } from '../lib/components.js';

const FILTERS = ['all', 'warning', 'info'];

/**
 * Renders the view.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  const { ui } = ctx;
  const count = filter => (filter === 'all' ? state.findings : state.findings.filter(finding => finding.severity === filter)).length;
  const shown = state.findings.filter(finding => ui.severity === 'all' || finding.severity === ui.severity);

  return section(
    {
      title: 'Advisor',
      hint: 'What the advisors noticed in the world and in the systems, and what to do about it.',
      flush: true,
      actions: segmented({
        label: 'Severity',
        options: FILTERS.map(filter => ({ value: filter, label: `${filter === 'all' ? 'All' : filter[0].toUpperCase() + filter.slice(1)} ${count(filter)}` })),
        value: ui.severity,
        onChange: severity => ctx.set(() => { ui.severity = severity; })
      })
    },
    shown.length === 0 ? emptyState('Nothing to report here.', 'check') : h('ul', { class: 'findings' }, shown.map(finding)));
}

/**
 * One finding with its severity, message, suggestion and the id of the rule that raised it.
 *
 * @param {object} item The finding as the server describes it.
 * @returns {HTMLElement} The list item.
 */
function finding(item) {
  return h('li', { class: 'finding', 'data-severity': item.severity },
    h('span', { class: 'finding-icon', 'data-severity': item.severity }, icon(item.severity === 'warning' ? 'warning' : 'info')),
    h('div', { class: 'finding-body' },
      h('p', { class: 'finding-title' },
        h('span', { class: 'visually-hidden' }, `${item.severity}: `),
        h('strong', {}, item.subject),
        h('span', { class: 'muted' }, ` ${item.source}`)),
      h('p', {}, item.message),
      h('p', { class: 'muted' }, item.suggestion)),
    h('code', { class: 'finding-rule' }, item.ruleId));
}
