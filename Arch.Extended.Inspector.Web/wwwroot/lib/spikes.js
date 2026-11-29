/** What the dashboard says about slow runs of systems. Pure functions, nothing here touches the page. */

import { bytes } from './format.js';
import { viewAround } from './timeline-model.js';

/** An allocation this large is worth naming as a reason, smaller ones happen in every frame. */
export const NOTABLE_ALLOCATION_BYTES = 64 * 1024;

/**
 * The most likely reason a run was slow, from what the server measured.
 * A garbage collection during the run counts first: it stops every thread, so it explains a long run best.
 *
 * @param {{ collectionGeneration: number, allocatedBytes: number|null }} spike The slow run as the server describes it.
 * @returns {{ kind: 'gc'|'allocation'|'unknown', label: string }} The cause and its name.
 */
export function spikeCause(spike) {
  if (spike.collectionGeneration >= 0) {
    return { kind: 'gc', label: `GC gen ${spike.collectionGeneration}` };
  }

  if (spike.allocatedBytes !== null && spike.allocatedBytes >= NOTABLE_ALLOCATION_BYTES) {
    return { kind: 'allocation', label: `Allocated ${bytes(spike.allocatedBytes)}` };
  }

  return { kind: 'unknown', label: 'Unknown' };
}

/**
 * The view of the timeline that shows a spike with some context around it: a run takes a third of the view, but never less than one millisecond.
 *
 * @param {{ startUs: number, durationMs: number }} spike The slow run.
 * @returns {{ startUs: number, endUs: number }} The view, which may reach beyond the window, see clampView.
 */
export function viewAroundSpike(spike) {
  return viewAround(spike.startUs, spike.durationMs * 1000, 1);
}

/**
 * The spikes of one system, or all spikes if no system is named.
 *
 * @param {object[]} spikes The slow runs.
 * @param {string} [system] The name of the system.
 * @returns {object[]} The spikes.
 */
export function spikesOf(spikes, system) {
  return system ? spikes.filter(spike => spike.name === system) : spikes;
}

/**
 * Tells one spike from another, for remembering which one the user came for.
 *
 * @param {{ name: string, at: number }} spike The slow run.
 * @returns {string} The key.
 */
export function spikeKey(spike) {
  return `${spike.name}|${spike.at}`;
}
