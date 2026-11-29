/** What the dashboard says about single frames. Pure functions, nothing here touches the page. */

import { ms } from './format.js';

/** How long a frame may take to run at 60 frames per second, in milliseconds. */
export const FRAME_BUDGET_MS = 1000 / 60;

/** The name of what a frame spent outside of all systems: drawing, waiting for the display, the rest of the game. */
export const OUTSIDE_SYSTEMS = 'Outside systems';

/** A frame is a hitch if it took this many times as long as the usual one, and at least HITCH_MIN_EXTRA_MS longer. */
const HITCH_FACTOR = 1.5;
const HITCH_MIN_EXTRA_MS = 4;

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
 * Where the bars of a chart go: one for every frame, as wide as the room allows with a small gap, never narrower than one pixel.
 *
 * @param {number} count How many bars there are.
 * @param {{ left: number, width: number }} plot The part of the chart that holds the bars.
 * @param {number} [gap=1] The space between two bars.
 * @returns {{ x: number, width: number }[]} The bars.
 */
export function barLayout(count, plot, gap = 1) {
  if (count === 0) {
    return [];
  }

  const step = plot.width / count;
  const width = Math.max(1, step - gap);
  return Array.from({ length: count }, (_, index) => ({ x: plot.left + index * step, width }));
}

/**
 * The frame at a place on the screen.
 *
 * @param {number} x The place, from the left edge of the chart.
 * @param {number} count How many frames there are.
 * @param {{ left: number, width: number }} plot The part of the chart that holds the bars.
 * @returns {number|null} The index of the frame, or null if the place is outside of the bars.
 */
export function frameAt(x, count, plot) {
  const index = Math.floor(((x - plot.left) / plot.width) * count);
  return index >= 0 && index < count ? index : null;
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
