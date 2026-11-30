/**
 * What the dashboard says about how the game is doing, from the numbers the server reports: how the frames went, what the garbage collector did,
 * why a run was slow, and what deserves a look. Pure functions, nothing here touches the page.
 *
 * The overview and the report show these sentences, so both say the same thing.
 */

import { bytes, ms, plural } from './format.js';

// ---- Frames -----------------------------------------------------------------------------------

/** How long a frame may take to run at 60 frames per second, in milliseconds. */
export const FRAME_BUDGET_MS = 1000 / 60;

/** The name of what a frame spent outside of all systems: drawing, waiting for the display, the rest of the game. */
export const OUTSIDE_SYSTEMS = 'Outside systems';

/** A frame is a hitch if it took this many times as long as the usual one, and at least HITCH_MIN_EXTRA_MS longer. */
const HITCH_FACTOR = 1.5;
const HITCH_MIN_EXTRA_MS = 4;

/**
 * Whether a frame took notably longer than the usual ones, which a player sees as a stutter.
 *
 * @param {number} intervalMs How long the frame took.
 * @param {number} medianMs How long frames usually take.
 * @returns {boolean} True for a hitch.
 */
export function isHitch(intervalMs, medianMs) {
  return intervalMs > Math.max(medianMs * HITCH_FACTOR, medianMs + HITCH_MIN_EXTRA_MS);
}

/**
 * How the frames went. Without frames everything is zero.
 *
 * @param {number[]} intervals How long each frame took, in milliseconds.
 * @returns {{ count: number, medianMs: number, p95Ms: number, worstMs: number, hitches: number }} The statistics.
 */
export function frameStats(intervals) {
  if (intervals.length === 0) {
    return { count: 0, medianMs: 0, p95Ms: 0, worstMs: 0, hitches: 0 };
  }

  const sorted = [...intervals].sort((left, right) => left - right);
  const medianMs = percentile(sorted, 0.5);

  return {
    count: sorted.length,
    medianMs,
    p95Ms: percentile(sorted, 0.95),
    worstMs: sorted.at(-1),
    hitches: intervals.filter(interval => isHitch(interval, medianMs)).length
  };
}

/**
 * The value below which a share of the sorted values lies.
 *
 * @param {number[]} sorted The values in ascending order, at least one.
 * @param {number} share The share from 0 to 1.
 * @returns {number} The value.
 */
function percentile(sorted, share) {
  return sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * share))];
}

/**
 * The sentence under the frame chart.
 *
 * @param {object} stats The statistics, see frameStats.
 * @returns {string} The text.
 */
export function describeFrames(stats) {
  if (stats.count === 0) {
    return 'No frame was recorded yet. The game has to call Tick() on the inspector session every frame.';
  }

  const hitches = stats.hitches === 0 ? 'no hitches' : stats.hitches === 1 ? 'one hitch' : `${stats.hitches} hitches`;
  return `Median ${ms(stats.medianMs)}, 95th percentile ${ms(stats.p95Ms)}, worst ${ms(stats.worstMs)}, ${hitches} in ${stats.count} frames.`;
}

/**
 * What one frame was made of, for its tooltip: the systems that took time, the longest first, and what is left of the frame.
 *
 * @param {{ intervalMs: number[], systems: { name: string, values: number[] }[] }} frames The frames of the state.
 * @param {number} index The frame.
 * @returns {{ name: string, ms: number }[]} The parts.
 */
export function breakdown(frames, index) {
  const parts = frames.systems
    .map(series => ({ name: series.name, ms: series.values[index] }))
    .filter(part => part.ms > 0)
    .sort((left, right) => right.ms - left.ms);
  const rest = frames.intervalMs[index] - parts.reduce((sum, part) => sum + part.ms, 0);

  return rest > 0 ? [...parts, { name: OUTSIDE_SYSTEMS, ms: rest }] : parts;
}


// ---- Garbage collector ------------------------------------------------------------------------

/**
 * What the garbage collector did over the history. heapChange is how much the heap grew from the first sample to the last, which is negative if it shrank.
 *
 * @param {object} history The history of the state.
 * @returns {{ gen0: number, gen1: number, gen2: number, pauseMs: number, heapChange: number }} The summary.
 */
export function summarizeGc(history) {
  const sum = pick => history.gcCollections.reduce((total, sample) => total + pick(sample), 0);

  return {
    gen0: sum(sample => sample.gen0),
    gen1: sum(sample => sample.gen1),
    gen2: sum(sample => sample.gen2),
    pauseMs: history.gcPauseMs.reduce((total, value) => total + value, 0),
    heapChange: history.heapBytes.length < 2 ? 0 : history.heapBytes.at(-1) - history.heapBytes[0]
  };
}

/**
 * The sentence under the heap chart.
 *
 * @param {object} summary The summary, see summarizeGc.
 * @returns {string} The text.
 */
export function describeGc(summary) {
  const collections = summary.gen0 + summary.gen1 + summary.gen2;
  const done = collections === 0
    ? 'The garbage collector did not run.'
    : `${plural(collections, 'collection')} (${summary.gen0} young, ${summary.gen1} middle, ${summary.gen2} full), the game was stopped for ${ms(summary.pauseMs)} in total.`;
  const growth = summary.heapChange === 0 ? '' : ` The heap ${summary.heapChange > 0 ? 'grew' : 'shrank'} by ${bytes(Math.abs(summary.heapChange))}.`;

  return `${done}${growth}`;
}


// ---- Slow runs --------------------------------------------------------------------------------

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
 * Tells one spike from another, for remembering which one the user came for.
 *
 * @param {{ name: string, at: number }} spike The slow run.
 * @returns {string} The key.
 */
export function spikeKey(spike) {
  return `${spike.name}|${spike.at}`;
}


// ---- What needs attention ---------------------------------------------------------------------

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
