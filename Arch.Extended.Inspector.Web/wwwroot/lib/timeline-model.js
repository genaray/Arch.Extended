/**
 * The arithmetic of the timeline: which part of the trace is shown, which spans are in it and where they go. Pure functions, nothing here touches the page.
 * A time is in microseconds from the start of the trace window. A view is { startUs, endUs }.
 */

/** The smallest part of the trace that can be looked at, anything smaller is only noise of the clock. */
export const MIN_VIEW_US = 200;

/** The height of one row of spans in pixels. */
export const ROW_HEIGHT = 18;
/** The space above and below the rows of a lane in pixels. */
export const LANE_PADDING = 5;
/** How many rows a lane of one thread shows at most, deeper nesting is not drawn. */
export const MAX_ROWS = 4;

/** A pool of threads is one lane with this many rows at most, the work that runs at the same time lies in rows below each other. */
export const MAX_GROUP_ROWS = 6;
/** How many threads a pool needs before they are shown as one lane. */
const MIN_GROUP_SIZE = 3;

/**
 * Spans of one system share a name whatever the phase: 'MovementSystem.Update' belongs to 'MovementSystem'.
 *
 * @param {string} spanName The name of a span.
 * @returns {string} The name of the system.
 */
export function systemOf(spanName) {
  const dot = spanName.lastIndexOf('.');
  return dot > 0 ? spanName.slice(0, dot) : spanName;
}

/**
 * Shortens a name in the middle, so 'JobScheduler worker 4' and 'JobScheduler worker 5' stay apart.
 *
 * @param {string} text The text.
 * @param {number} length The most characters the result may have, the ellipsis included.
 * @returns {string} The text, cut if it was longer.
 */
export function clipMiddle(text, length) {
  if (text.length <= length) {
    return text;
  }

  const tail = Math.ceil((length - 1) / 2);
  const head = length - 1 - tail;
  return `${text.slice(0, head)}…${text.slice(text.length - tail)}`;
}

// ---- Views ------------------------------------------------------------------------------------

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
 * Whether a view shows the whole window.
 *
 * @param {{ startUs: number, endUs: number }} view The view.
 * @param {number} windowUs The length of the window.
 * @returns {boolean} True if nothing is left out.
 */
export function isFullView(view, windowUs) {
  return view.startUs <= 0 && view.endUs >= windowUs;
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

// ---- Ticks ------------------------------------------------------------------------------------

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

// ---- Lanes ------------------------------------------------------------------------------------

/**
 * Gives every span of one thread a row: a span inside another span goes one row below it, so it is drawn under its parent and not over it.
 *
 * @param {{ startUs: number, durationUs: number }[]} spans The spans of one thread.
 * @returns {{ span: object, row: number }[]} The spans with their rows, in the order of the start.
 */
export function assignRows(spans) {
  const ordered = [...spans].sort((left, right) => left.startUs - right.startUs || right.durationUs - left.durationUs);
  const openEnds = [];

  return ordered.map(span => {
    while (openEnds.length > 0 && openEnds.at(-1) <= span.startUs) {
      openEnds.pop();
    }

    const row = openEnds.length;
    openEnds.push(span.startUs + span.durationUs);
    return { span, row };
  });
}

/**
 * Whether a span is at least partly in a view.
 *
 * @param {{ startUs: number, durationUs: number }} span The span.
 * @param {{ startUs: number, endUs: number }} view The view.
 * @returns {boolean} True if they overlap.
 */
export function isInView(span, view) {
  return span.startUs < view.endUs && span.startUs + span.durationUs > view.startUs;
}

/**
 * The threads as the lanes will show them, in the order of the ids. Threads of one pool, which share
 * their name apart from a number at the end ('JobScheduler worker 4'), are one entry if there are enough of them, since twenty lanes of
 * the same kind say less than one. Without grouping every thread is its own.
 *
 * @param {{ id: number, name: string }[]} threads The threads of the trace.
 * @param {boolean} groupPools Whether pools of threads are shown as one lane.
 * @returns {{ thread: { id: number, name: string }, threadIds: Set<number>, grouped: boolean }[]} The entries.
 */
export function groupThreads(threads, groupPools) {
  const ordered = [...threads].sort((left, right) => left.id - right.id);
  const pools = new Map();
  for (const thread of ordered) {
    const key = poolOf(thread.name);
    pools.set(key, [...(pools.get(key) ?? []), thread]);
  }

  const entries = [];
  for (const thread of ordered) {
    const members = pools.get(poolOf(thread.name));
    if (!groupPools || members.length < MIN_GROUP_SIZE) {
      entries.push({ thread, threadIds: new Set([thread.id]), grouped: false });
    } else if (members[0] === thread) {
      entries.push({ thread: { id: thread.id, name: `${poolOf(thread.name)} ×${members.length}` }, threadIds: new Set(members.map(member => member.id)), grouped: true });
    }
  }

  return entries;
}

/**
 * The name of a thread without the number at its end, which is what the threads of one pool have in common.
 *
 * @param {string} name The name of the thread.
 * @returns {string} The name of its pool.
 */
function poolOf(name) {
  return name.replace(/\s*\d+$/, '') || name;
}

/**
 * One lane per entry of groupThreads. Only spans in the view are in a lane, and with hideIdle only lanes that have any.
 * Systems in hiddenSystems are left out. The lanes follow each other from the top.
 *
 * @param {{ threads: object[], spans: object[] }} trace The trace of the state.
 * @param {object} options
 * @param {{ startUs: number, endUs: number }} options.view The part of the window that is shown.
 * @param {boolean} options.hideIdle Whether lanes without a span are left out.
 * @param {Set<string>} [options.hiddenSystems] The systems the user switched off.
 * @param {boolean} [options.groupPools=false] Whether pools of threads are one lane.
 * @returns {{ thread: object, threadIds: Set<number>, items: { span: object, row: number }[], rows: number, top: number, height: number }[]} The lanes.
 */
export function buildLanes(trace, { view, hideIdle, hiddenSystems = new Set(), groupPools = false }) {
  const lanes = [];
  let top = 0;

  for (const { thread, threadIds, grouped } of groupThreads(trace.threads, groupPools)) {
    const spans = trace.spans.filter(span => threadIds.has(span.thread) && isInView(span, view) && !hiddenSystems.has(systemOf(span.name)));
    if (hideIdle && spans.length === 0) {
      continue;
    }

    const items = assignRows(spans);
    const rows = Math.min(grouped ? MAX_GROUP_ROWS : MAX_ROWS, 1 + items.reduce((deepest, item) => Math.max(deepest, item.row), 0));
    const height = rows * ROW_HEIGHT + 2 * LANE_PADDING;
    lanes.push({ thread, threadIds, items, rows, top, height });
    top += height;
  }

  return lanes;
}

/**
 * The height of all lanes together.
 *
 * @param {{ top: number, height: number }[]} lanes The lanes.
 * @returns {number} The height in pixels.
 */
export function lanesHeight(lanes) {
  const last = lanes.at(-1);
  return last ? last.top + last.height : 0;
}

/**
 * The lane and row at a height.
 *
 * @param {{ top: number, height: number, rows: number }[]} lanes The lanes.
 * @param {number} y The height from the top of the lanes.
 * @returns {{ lane: object, row: number }|null} The place, or null if there is nothing at it.
 */
export function locate(lanes, y) {
  const lane = lanes.find(candidate => y >= candidate.top && y < candidate.top + candidate.height);
  if (!lane) {
    return null;
  }

  const row = Math.floor((y - lane.top - LANE_PADDING) / ROW_HEIGHT);
  return row >= 0 && row < lane.rows ? { lane, row } : null;
}

/**
 * The span of a row at a time. If spans overlap in one row, the one that starts last is on top.
 *
 * @param {{ items: { span: object, row: number }[] }} lane The lane.
 * @param {number} row The row.
 * @param {number} timeUs The time.
 * @returns {object|null} The span, or null if there is none.
 */
export function spanAt(lane, row, timeUs) {
  let hit = null;
  for (const item of lane.items) {
    if (item.row === row && timeUs >= item.span.startUs && timeUs <= item.span.startUs + item.span.durationUs) {
      hit = item.span;
    }
  }

  return hit;
}

/**
 * The slow run at a time on one of some threads, if there is one.
 *
 * @param {{ thread: number, startUs: number, durationMs: number }[]} spikes The slow runs.
 * @param {Set<number>} threadIds The threads of the lane.
 * @param {number} timeUs The time.
 * @returns {object|null} The slow run, or null if there is none.
 */
export function spikeAt(spikes, threadIds, timeUs) {
  return spikes.find(spike => threadIds.has(spike.thread) && timeUs >= spike.startUs && timeUs <= spike.startUs + spike.durationMs * 1000) ?? null;
}
