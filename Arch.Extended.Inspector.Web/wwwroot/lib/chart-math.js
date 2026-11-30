/**
 * The arithmetic behind the charts: the points of a sparkline, scales, ticks and stacking for the charts over time, the places of the bars
 * of the frame chart, and the squarified treemap. Pure functions, the drawing is in charts.js.
 */

// ---- Sparkline --------------------------------------------------------------------------------

/**
 * The points of a line chart. The values fill the height from their lowest to their highest, a flat line runs through the middle.
 * Without two values there is nothing to draw.
 *
 * @param {number[]} values The values over time.
 * @param {number} width The width of the chart.
 * @param {number} height The height of the chart.
 * @param {number} [padding=3] The room kept free above and below the line.
 * @returns {string[]} The points as 'x,y' pairs, empty if there are fewer than two values.
 */
export function sparklinePoints(values, width, height, padding = 3) {
  if (values.length < 2) {
    return [];
  }

  const min = Math.min(...values);
  const span = Math.max(...values) - min;
  const step = width / (values.length - 1);
  const y = value => (span === 0 ? height / 2 : height - padding - ((value - min) / span) * (height - 2 * padding));

  return values.map((value, index) => `${(index * step).toFixed(1)},${y(value).toFixed(1)}`);
}

// ---- Charts over time -------------------------------------------------------------------------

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


// ---- Frame bars -------------------------------------------------------------------------------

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

// ---- Treemap ----------------------------------------------------------------------------------

/**
 * Lays out items as rectangles whose areas are proportional to their value, as squares as possible (squarified treemap).
 * Items without a positive value are left out.
 *
 * @param {{ value: number }[]} items The items to place.
 * @param {number} width The width of the area.
 * @param {number} height The height of the area.
 * @returns {{ item: object, x: number, y: number, w: number, h: number }[]} The rectangles, the largest first.
 */
export function treemap(items, width, height) {
  const sorted = items.filter(item => item.value > 0).sort((left, right) => right.value - left.value);
  const total = sorted.reduce((sum, item) => sum + item.value, 0);
  if (total === 0) {
    return [];
  }

  const scale = (width * height) / total;
  let pending = sorted.map(item => ({ item, area: item.value * scale }));
  let free = { x: 0, y: 0, w: width, h: height };
  const placed = [];

  while (pending.length > 0) {
    const side = Math.min(free.w, free.h);
    let count = 1;
    while (count < pending.length && worstRatio(pending.slice(0, count + 1), side) <= worstRatio(pending.slice(0, count), side)) {
      count++;
    }

    free = placeRow(pending.slice(0, count), free, side, placed);
    pending = pending.slice(count);
  }

  return placed;
}

/**
 * The worst aspect ratio among the rectangles of a row, if the row is laid along a side. The squarified treemap adds items to a row as long as this does not get worse.
 *
 * @param {{ area: number }[]} row The items of the row.
 * @param {number} side The length of the side the row is laid along.
 * @returns {number} The ratio, one is a square.
 */
function worstRatio(row, side) {
  const sum = row.reduce((total, node) => total + node.area, 0);
  const largest = Math.max(...row.map(node => node.area));
  const smallest = Math.min(...row.map(node => node.area));
  return Math.max((side * side * largest) / (sum * sum), (sum * sum) / (side * side * smallest));
}

/**
 * Places a row along the shorter side of the free space and returns what is left.
 *
 * @param {{ item: object, area: number }[]} row The items of the row.
 * @param {{ x: number, y: number, w: number, h: number }} free The free space.
 * @param {number} side The length of the shorter side of the free space.
 * @param {object[]} placed Receives the rectangles of the row.
 * @returns {{ x: number, y: number, w: number, h: number }} The space that is still free.
 */
function placeRow(row, free, side, placed) {
  const thickness = row.reduce((total, node) => total + node.area, 0) / side;

  if (free.w >= free.h) {
    let y = free.y;
    for (const node of row) {
      const height = node.area / thickness;
      placed.push({ item: node.item, x: free.x, y, w: thickness, h: height });
      y += height;
    }

    return { x: free.x + thickness, y: free.y, w: free.w - thickness, h: free.h };
  }

  let x = free.x;
  for (const node of row) {
    const width = node.area / thickness;
    placed.push({ item: node.item, x, y: free.y, w: width, h: thickness });
    x += width;
  }

  return { x: free.x, y: free.y + thickness, w: free.w, h: free.h - thickness };
}
