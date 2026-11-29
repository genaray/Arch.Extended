/** What the dashboard says about the garbage collector. Pure functions, nothing here touches the page. */

import { bytes, ms, plural } from './format.js';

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
