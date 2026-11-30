/**
 * The lanes of the timeline: which thread gets which lane, which row a span lies in, and what is under a place of the picture.
 * Pure functions, nothing here touches the page. The part of the window that is shown comes from timeline-zoom.js.
 */

/** The height of one row of spans in pixels. */
export const ROW_HEIGHT = 18;
/** The space above and below the rows of a lane in pixels. */
export const LANE_PADDING = 5;
/** How many rows a lane of one thread shows at most, deeper nesting is not drawn. */
const MAX_ROWS = 4;

/** A pool of threads is one lane with this many rows at most, the work that runs at the same time lies in rows below each other. */
const MAX_GROUP_ROWS = 6;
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

