/** What deserves a look, as one short list: the findings of the advisors and the systems that had slow runs lately. Pure functions. */

import { spikeCause } from './spikes.js';

/** Slow runs older than this are history, not something to look at now. */
export const RECENT_MS = 60_000;

/**
 * The things that need attention, most important first: warnings, then systems with slow runs, then hints.
 * Slow runs of one system are one entry, so a system that stutters does not push everything else out of the list.
 * An item is { kind, tone, title, text, spike }: kind is 'finding' or 'spikes', tone is 'warn' or 'info', spike is the run of a system that the entry leads to:
 * the worst one the timeline still reaches, or the worst one if none is.
 *
 * @param {object} state The state of the server.
 * @param {number} limit How many items to return at most.
 * @returns {object[]} The items.
 */
export function attentionItems(state, limit) {
  const findings = state.findings.map(finding => ({
    kind: 'finding',
    tone: finding.severity === 'warning' ? 'warn' : 'info',
    title: finding.subject,
    text: finding.message
  }));

  const items = [
    ...findings.filter(item => item.tone === 'warn'),
    ...slowSystems(state),
    ...findings.filter(item => item.tone === 'info')
  ];

  return items.slice(0, limit);
}

/**
 * One item for every system that had slow runs in the last minute.
 *
 * @param {object} state The state of the server.
 * @returns {object[]} The items, in the order the systems first appear in the spikes.
 */
function slowSystems(state) {
  const now = Date.parse(state.capturedAt);
  const recent = state.systems.spikes.filter(spike => now - spike.at <= RECENT_MS);
  return [...groupByName(recent)].map(([name, spikes]) => {
    const worst = slowest(spikes);
    const reachable = spikes.filter(spike => spike.startUs !== null);
    const cause = spikeCause(worst);

    return {
      kind: 'spikes',
      tone: 'warn',
      title: name,
      text: `${spikes.length === 1 ? 'One slow run' : `${spikes.length} slow runs`} in the last minute, the worst took ${worst.durationMs.toFixed(1)} ms${cause.kind === 'unknown' ? '' : ` (${cause.label})`}.`,
      spike: reachable.length > 0 ? slowest(reachable) : worst
    };
  });
}

/**
 * The longest of some slow runs.
 *
 * @param {object[]} spikes The runs, at least one.
 * @returns {object} The run that took longest.
 */
function slowest(spikes) {
  return spikes.reduce((worst, spike) => (spike.durationMs > worst.durationMs ? spike : worst));
}

/**
 * Groups items by their name.
 *
 * @param {{ name: string }[]} items The items.
 * @returns {Map<string, object[]>} The items of each name, in the order the names first appear.
 */
function groupByName(items) {
  const groups = new Map();
  for (const item of items) {
    groups.set(item.name, [...(groups.get(item.name) ?? []), item]);
  }

  return groups;
}
