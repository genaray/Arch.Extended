/** The views of the dashboard. Each view module exports render(state, ctx), the list below says how they show up in the sidebar. */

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
