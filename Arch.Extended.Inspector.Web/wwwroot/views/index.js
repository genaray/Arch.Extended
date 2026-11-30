/**
 * The views of the dashboard and their addresses. Each view module exports render(state, ctx), the list below says how they show up in the sidebar.
 * The address of the page, its hash, names the open view and, in the entity view, the selected entity: '#entities/7.2'.
 */

import * as entities from './entities.js';
import * as findings from './findings.js';
import * as metrics from './metrics.js';
import * as overview from './overview.js';
import * as systems from './systems.js';
import * as timeline from './timeline.js';
import * as world from './world.js';

/** The views of the dashboard, in the order of the sidebar. */
export const VIEWS = [
  { id: 'overview', title: 'Overview', group: 'Monitor', icon: 'dashboard', subtitle: 'How the game is doing right now', render: overview.render },
  { id: 'systems', title: 'Systems', group: 'Monitor', icon: 'cpu', subtitle: 'What each system costs and what it touches', render: systems.render },
  { id: 'timeline', title: 'Timeline', group: 'Monitor', icon: 'timeline', subtitle: 'What ran on which thread and core', render: timeline.render },
  { id: 'world', title: 'World', group: 'Data', icon: 'layers', subtitle: 'Archetypes, components and where the memory goes', render: world.render },
  { id: 'entities', title: 'Entities', group: 'Data', icon: 'list', subtitle: 'Browse entities and look into their components', render: entities.render },
  { id: 'findings', title: 'Findings', group: 'Insight', icon: 'warning', subtitle: 'What the advisors noticed, and what to do about it', render: findings.render },
  { id: 'metrics', title: 'Metrics', group: 'Insight', icon: 'chart', subtitle: 'Prometheus, Grafana and OpenTelemetry', render: metrics.render }
];

/**
 * Reads an address like '#entities/7.2': the view, and the entity if there is one. Anything else gives no entity.
 *
 * @param {string} hash The hash of the address of the page.
 * @returns {{ view: string, entity: { id: number, version: number }|null }} The view and the entity.
 */
export function parseHash(hash) {
  const [view, rest] = hash.replace(/^#/, '').split('/');
  const match = /^(\d+)\.(\d+)$/.exec(rest ?? '');
  return { view, entity: match ? { id: Number(match[1]), version: Number(match[2]) } : null };
}

/**
 * The address of a view, and of an entity in it. Only the entity view has entities.
 *
 * @param {string} view The id of the view.
 * @param {{ id: number, version: number }|null} entity The selected entity.
 * @returns {string} The hash.
 */
export function hashFor(view, entity) {
  return view === 'entities' && entity ? `#entities/${entity.id}.${entity.version}` : `#${view}`;
}
