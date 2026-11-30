/**
 * The arithmetic of the timeline view: which part of the trace window is shown, where a time is on the screen, and the marks of the time axis.
 * A time is in microseconds from the start of the trace window. A view is { startUs, endUs }. Pure functions, nothing here touches the page.
 */

/** The smallest part of the trace that can be looked at, anything smaller is only noise of the clock. */
export const MIN_VIEW_US = 200;

/**
 * The view that shows the whole window.
 *
 * @param {number} windowUs The length of the window.
 * @returns {{ startUs: number, endUs: number }} The view.
 */
export function fullView(windowUs) {
  return { startUs: 0, endUs: windowUs };
}

/**
 * The last part of the window, which is the present as long as the window moves on.
 *
 * @param {number} windowUs The length of the window.
 * @param {number} lengthMs How much of the end of the window is shown.
 * @returns {{ startUs: number, endUs: number }} The view.
 */
export function trailingView(windowUs, lengthMs) {
  return clampView({ startUs: windowUs - lengthMs * 1000, endUs: windowUs }, windowUs);
}

/**
 * Keeps a view inside the window and wide enough to see anything. The width is kept as far as the window allows.
 *
 * @param {{ startUs: number, endUs: number }} view The view.
 * @param {number} windowUs The length of the window.
 * @returns {{ startUs: number, endUs: number }} The corrected view.
 */
export function clampView(view, windowUs) {
  const length = Math.min(Math.max(view.endUs - view.startUs, MIN_VIEW_US), windowUs);
  const startUs = Math.min(Math.max(view.startUs, 0), windowUs - length);
  return { startUs, endUs: startUs + length };
}

/**
 * Zooms around a point of time, which stays where it is on the screen.
 *
 * @param {{ startUs: number, endUs: number }} view The current view.
 * @param {number} focusUs The point in time to zoom around.
 * @param {number} factor Below one zooms in, above one zooms out.
 * @param {number} windowUs The length of the window.
 * @returns {{ startUs: number, endUs: number }} The new view.
 */
export function zoomView(view, focusUs, factor, windowUs) {
  const length = view.endUs - view.startUs;
  const newLength = Math.min(Math.max(length * factor, MIN_VIEW_US), windowUs);
  const share = (focusUs - view.startUs) / length;
  const startUs = focusUs - share * newLength;

  return clampView({ startUs, endUs: startUs + newLength }, windowUs);
}

/**
 * Moves a view in time without changing its length, as far as the window allows.
 *
 * @param {{ startUs: number, endUs: number }} view The current view.
 * @param {number} deltaUs How far to move, negative moves back in time.
 * @param {number} windowUs The length of the window.
 * @returns {{ startUs: number, endUs: number }} The new view.
 */
export function panView(view, deltaUs, windowUs) {
  return clampView({ startUs: view.startUs + deltaUs, endUs: view.endUs + deltaUs }, windowUs);
}

/**
 * The part of the window that is shown, from what the user chose: a view they moved to, or the last part of the window, or all of it. A view wins over a preset.
 *
 * @param {{ view: { startUs: number, endUs: number }|null, presetMs: number|null }} choice What the user chose.
 * @param {number} windowUs The length of the window.
 * @returns {{ startUs: number, endUs: number }} The view.
 */
export function effectiveView({ view, presetMs }, windowUs) {
  if (view) {
    return clampView(view, windowUs);
  }

  return presetMs ? trailingView(windowUs, presetMs) : fullView(windowUs);
}

/**
 * Where a time is on the screen.
 *
 * @param {number} timeUs The time.
 * @param {{ startUs: number, endUs: number }} view The part of the window that is shown.
 * @param {{ left: number, width: number }} plot The part of the screen that shows the view.
 * @returns {number} The x coordinate.
 */
export function toX(timeUs, view, plot) {
  return plot.left + ((timeUs - view.startUs) / (view.endUs - view.startUs)) * plot.width;
}

/**
 * The time at a place on the screen, the other way round of toX.
 *
 * @param {number} x The x coordinate.
 * @param {{ startUs: number, endUs: number }} view The part of the window that is shown.
 * @param {{ left: number, width: number }} plot The part of the screen that shows the view.
 * @returns {number} The time.
 */
export function toTime(x, view, plot) {
  return view.startUs + ((x - plot.left) / plot.width) * (view.endUs - view.startUs);
}

/**
 * A view that shows something with some room around it. A view is never shorter than a millisecond.
 *
 * @param {number} startUs When the thing starts.
 * @param {number} durationUs How long it takes.
 * @param {number} padding How much room each side gets, as a share of the length of the thing: 1 makes the thing a third of the view.
 * @returns {{ startUs: number, endUs: number }} The view, which may reach beyond the window, see clampView.
 */
export function viewAround(startUs, durationUs, padding) {
  const length = Math.max(durationUs * (1 + 2 * padding), 1000);
  const from = startUs - (length - durationUs) / 2;
  return { startUs: from, endUs: from + length };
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
 * Marks for the time axis, from the oldest to now. They are counted back from the end of the window, because 'now' is what
 * a person orients by: the marks say '−1 s', '−0.5 s', 'now'. At most about target marks, at round distances.
 *
 * @param {{ startUs: number, endUs: number }} view The part of the window that is shown.
 * @param {number} windowUs The length of the window.
 * @param {number} [target=6] About how many marks are wanted.
 * @returns {{ us: number, label: string }[]} The marks, the oldest first.
 */
export function timeTicks(view, windowUs, target = 6) {
  const step = niceStep((view.endUs - view.startUs) / target);
  const agoFrom = windowUs - view.endUs;
  const agoTo = windowUs - view.startUs;
  const ticks = [];

  for (let ago = Math.ceil(agoFrom / step) * step; ago <= agoTo; ago += step) {
    ticks.push({ us: windowUs - ago, label: ago === 0 ? 'now' : `−${inUnitOf(step, ago)}` });
  }

  return ticks.reverse();
}

/**
 * A length of time with the unit that fits its size.
 *
 * @param {number} us The time in microseconds.
 * @returns {string} The text, for example '1.5 ms'.
 */
export function duration(us) {
  if (us >= 1_000_000) {
    return `${trim(us / 1_000_000)} s`;
  }

  return us >= 1000 ? `${trim(us / 1000)} ms` : `${trim(us)} µs`;
}

/**
 * The smallest of 1, 2, 5 times a power of ten that is at least as large as the wanted step.
 *
 * @param {number} wanted The step to reach.
 * @returns {number} The round step.
 */
export function niceStep(wanted) {
  const power = 10 ** Math.floor(Math.log10(wanted));
  return [1, 2, 5, 10].map(factor => factor * power).find(step => step >= wanted);
}

/**
 * A length of time in the unit that fits the distance between marks, so all marks of an axis are written alike.
 *
 * @param {number} step The distance between marks in microseconds.
 * @param {number} us The time to write.
 * @returns {string} The text.
 */
function inUnitOf(step, us) {
  if (step >= 100_000) {
    return `${trim(us / 1_000_000)} s`;
  }

  return step >= 1000 ? `${trim(us / 1000)} ms` : `${trim(us)} µs`;
}

/** Writes a number with at most three decimals and no trailing zeros. */
function trim(value) {
  return String(Number(value.toFixed(3)));
}

