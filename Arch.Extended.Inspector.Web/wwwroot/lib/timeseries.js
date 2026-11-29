/** The math behind the charts: scales, ticks and stacking. Pure functions, the drawing is in charts.js. */

/**
 * Round numbers to label an axis that goes from zero to max: 0, 5, 10, 15 and not 0, 4.3, 8.6.
 *
 * @param {number} max The largest value to show.
 * @param {number} [target=4] About how many ticks are wanted.
 * @returns {{ ticks: number[], top: number }} The ticks, and the top of the axis, which is the last tick.
 */
export function niceTicks(max, target = 4) {
  if (!(max > 0)) {
    return { ticks: [0, 1], top: 1 };
  }

  const rough = max / target;
  const magnitude = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 2.5, 5, 10].map(factor => factor * magnitude).find(candidate => candidate >= rough);
  const count = Math.ceil(max / step);
  const ticks = Array.from({ length: count + 1 }, (_, index) => +(index * step).toPrecision(12));

  return { ticks, top: ticks[ticks.length - 1] };
}

/**
 * The index of the sample closest to a position.
 *
 * @param {number} count How many samples there are.
 * @param {number} position The position from 0 to 1 over the samples.
 * @returns {number} The index, kept inside of the samples.
 */
export function nearestIndex(count, position) {
  if (count <= 1) {
    return 0;
  }

  return Math.max(0, Math.min(count - 1, Math.round(position * (count - 1))));
}

/**
 * Stacks series on top of each other.
 *
 * @param {number[][]} seriesValues The values of each series, all of the same length.
 * @returns {{ bottom: number, top: number }[][]} For each series the lower and the upper edge at every sample.
 */
export function stack(seriesValues) {
  const lower = new Array(seriesValues[0]?.length ?? 0).fill(0);

  return seriesValues.map(values => values.map((value, index) => {
    const bottom = lower[index];
    lower[index] = bottom + value;
    return { bottom, top: lower[index] };
  }));
}

/**
 * The highest value, or the highest sum if the series are stacked.
 *
 * @param {number[][]} seriesValues The values of each series.
 * @param {boolean} stacked Whether the series are added up.
 * @returns {number} The highest value, zero without series.
 */
export function highest(seriesValues, stacked) {
  if (seriesValues.length === 0) {
    return 0;
  }

  const length = seriesValues[0].length;
  let max = 0;
  for (let index = 0; index < length; index++) {
    const column = seriesValues.map(values => values[index] ?? 0);
    max = Math.max(max, stacked ? column.reduce((sum, value) => sum + value, 0) : Math.max(...column));
  }

  return max;
}

/**
 * Positions of the labels of the time axis: evenly spread, first and last included.
 *
 * @param {number} count How many samples there are.
 * @param {number} [labels=5] How many labels fit.
 * @returns {number[]} The indexes of the samples to label.
 */
export function timeTickIndexes(count, labels = 5) {
  if (count <= labels) {
    return Array.from({ length: count }, (_, index) => index);
  }

  return Array.from({ length: labels }, (_, index) => Math.round((index * (count - 1)) / (labels - 1)));
}

/**
 * A time of day for the axis.
 *
 * @param {number} milliseconds A time in milliseconds since 1970.
 * @returns {string} The local time as hh:mm:ss.
 */
export function clock(milliseconds) {
  const date = new Date(milliseconds);
  return [date.getHours(), date.getMinutes(), date.getSeconds()].map(part => String(part).padStart(2, '0')).join(':');
}
