/** Draws the timeline on a canvas. Knows nothing of the pointer or the page around it, that is the job of timeline-canvas.js. */

import { prepareCanvas } from '../lib/canvas.js';
import { clipEnd, percent } from '../lib/format.js';
import { vizColor } from '../lib/palette.js';
import { ROW_HEIGHT, LANE_PADDING, clipMiddle, lanesHeight, systemOf, timeTicks, toX } from '../lib/timeline-model.js';

/** The width of the column with the names of the threads, in pixels. */
export const LABEL_WIDTH = 228;
/** The height of the time axis above the lanes, in pixels. */
export const AXIS_HEIGHT = 30;

const MIN_SPAN_WIDTH = 2;
const MIN_LABELED_WIDTH = 44;
const EMPTY_HEIGHT = 120;
const SPAN_RADIUS = 3;
const CHARACTER_WIDTH = 6.4;
const MAX_THREAD_NAME_LENGTH = 27;
const FOCUSED_SPIKE_ALPHA = 0.16;
const POINTER_LINE_ALPHA = 0.5;
const FONT = '11.5px Inter Variable, system-ui, sans-serif';

/**
 * The part of the canvas that shows the view, to the right of the thread names.
 *
 * @param {number} width The width of the canvas.
 * @returns {{ left: number, width: number }} The plot.
 */
export function plotOf(width) {
  return { left: LABEL_WIDTH, width: Math.max(1, width - LABEL_WIDTH) };
}

/**
 * The height the canvas needs.
 *
 * @param {object[]} lanes The lanes.
 * @returns {number} The height in pixels, with room for a message if there are no lanes.
 */
export function timelineHeight(lanes) {
  return lanes.length === 0 ? AXIS_HEIGHT + EMPTY_HEIGHT : AXIS_HEIGHT + lanesHeight(lanes);
}

/**
 * Draws one picture, which resizes and clears the canvas.
 *
 * @param {HTMLCanvasElement} canvas The canvas.
 * @param {number} width The width in css pixels.
 * @param {{ lanes: object[], view: object, windowUs: number, spikes: object[], utilization: Map<number, number> }} model What to draw.
 * @param {{ x: number, y: number }|null} pointer The place of the pointer in canvas coordinates while it is over the canvas, otherwise null.
 */
export function paintTimeline(canvas, width, model, pointer) {
  const height = timelineHeight(model.lanes);
  const { context, styles, color } = prepareCanvas(canvas, width, height);
  canvas.style.height = `${height}px`;
  context.font = FONT;
  context.textBaseline = 'middle';

  const theme = { color, styles };
  const plot = plotOf(width);

  paintBackground(context, theme, model, width, height);
  paintGrid(context, theme, model, plot, height);

  if (model.lanes.length === 0) {
    paintEmpty(context, theme, plot, height);
  } else {
    paintSpans(context, theme, model, plot);
    paintSpikes(context, theme, model, plot);
    paintPointer(context, theme, model, plot, pointer, height);
  }

  paintLabels(context, theme, model, width);
  paintAxis(context, theme, model, plot);
}

/** Fills the canvas and shades every other lane. */
function paintBackground(context, theme, model, width, height) {
  context.fillStyle = theme.color('--surface');
  context.fillRect(0, 0, width, height);

  model.lanes.forEach((lane, index) => {
    context.fillStyle = index % 2 === 0 ? theme.color('--surface-raised') : theme.color('--surface');
    context.fillRect(0, AXIS_HEIGHT + lane.top, width, lane.height);
  });
}

/** The vertical lines at the marks of the time axis. */
function paintGrid(context, theme, model, plot, height) {
  context.fillStyle = theme.color('--line');
  for (const tick of timeTicks(model.view, model.windowUs)) {
    context.fillRect(Math.round(toX(tick.us, model.view, plot)), AXIS_HEIGHT, 1, height - AXIS_HEIGHT);
  }
}

/** The message for a part of the window in which nothing was traced. */
function paintEmpty(context, theme, plot, height) {
  context.fillStyle = theme.color('--text-muted');
  context.textAlign = 'center';
  context.fillText('Nothing was traced in this part of the window.', plot.left + plot.width / 2, AXIS_HEIGHT + (height - AXIS_HEIGHT) / 2);
  context.textAlign = 'left';
}

/** The spans are cut off at the edges of the plot, so what lies outside the view never reaches the thread names. */
function paintSpans(context, theme, model, plot) {
  context.save();
  context.beginPath();
  context.rect(plot.left, AXIS_HEIGHT, plot.width, lanesHeight(model.lanes));
  context.clip();

  for (const lane of model.lanes) {
    for (const { span, row } of lane.items) {
      if (row < lane.rows) {
        paintSpan(context, theme, model, plot, lane, span, row);
      }
    }
  }

  context.restore();
}

/**
 * One span as a rounded bar in the color of its system, with its name if there is room.
 *
 * @param {CanvasRenderingContext2D} context The context.
 * @param {object} theme The colors of the theme.
 * @param {object} model What is drawn.
 * @param {{ left: number, width: number }} plot The part of the canvas that shows the view.
 * @param {object} lane The lane of the span.
 * @param {object} span The span.
 * @param {number} row The row of the span inside of the lane.
 */
function paintSpan(context, theme, model, plot, lane, span, row) {
  const left = toX(span.startUs, model.view, plot);
  const width = Math.max(MIN_SPAN_WIDTH, toX(span.startUs + span.durationUs, model.view, plot) - left);
  const top = AXIS_HEIGHT + lane.top + LANE_PADDING + row * ROW_HEIGHT;

  context.fillStyle = vizColor(systemOf(span.name), theme.styles);
  roundedRect(context, left, top, width, ROW_HEIGHT - 3, SPAN_RADIUS);
  context.fill();

  if (width >= MIN_LABELED_WIDTH) {
    context.fillStyle = theme.color('--on-viz');
    context.textAlign = 'left';
    const visibleLeft = Math.max(left, plot.left);
    context.fillText(clipEnd(span.name, Math.floor((left + width - visibleLeft - 8) / CHARACTER_WIDTH)), visibleLeft + 5, top + (ROW_HEIGHT - 3) / 2 + 0.5);
  }
}

/** A slow run is outlined, so it is found without reading anything. The one the user came for is also shaded. */
function paintSpikes(context, theme, model, plot) {
  context.save();
  context.beginPath();
  context.rect(plot.left, AXIS_HEIGHT, plot.width, lanesHeight(model.lanes));
  context.clip();
  context.strokeStyle = theme.color('--danger');
  context.fillStyle = theme.color('--danger');
  context.lineWidth = 2;

  for (const spike of model.spikes) {
    const lane = model.lanes.find(candidate => candidate.threadIds.has(spike.thread));
    if (!lane) {
      continue;
    }

    const left = toX(spike.startUs, model.view, plot);
    const width = Math.max(MIN_SPAN_WIDTH, toX(spike.startUs + spike.durationMs * 1000, model.view, plot) - left);
    const top = AXIS_HEIGHT + lane.top + 1;

    if (spike.focused) {
      context.globalAlpha = FOCUSED_SPIKE_ALPHA;
      context.fillRect(left, top, width, lane.height - 2);
      context.globalAlpha = 1;
    }

    context.strokeRect(left - 1, top, width + 2, lane.height - 2);
  }

  context.restore();
}

/** A thin line at the pointer, so the time under it can be followed over all lanes. */
function paintPointer(context, theme, model, plot, pointer, height) {
  if (!pointer || pointer.x < plot.left || pointer.x > plot.left + plot.width) {
    return;
  }

  context.fillStyle = theme.color('--text-faint');
  context.globalAlpha = POINTER_LINE_ALPHA;
  context.fillRect(Math.round(pointer.x), AXIS_HEIGHT, 1, height - AXIS_HEIGHT);
  context.globalAlpha = 1;
}

/** The names of the threads, in a column of their own. It covers the lanes so that long spans do not run under the names. */
function paintLabels(context, theme, model, width) {
  model.lanes.forEach((lane, index) => {
    const middle = AXIS_HEIGHT + lane.top + lane.height / 2;
    context.fillStyle = index % 2 === 0 ? theme.color('--surface-raised') : theme.color('--surface');
    context.fillRect(0, AXIS_HEIGHT + lane.top, LABEL_WIDTH, lane.height);

    context.fillStyle = theme.color('--text');
    context.textAlign = 'left';
    context.fillText(clipMiddle(lane.thread.name, MAX_THREAD_NAME_LENGTH), 14, middle);

    context.fillStyle = theme.color('--text-faint');
    context.textAlign = 'right';
    context.fillText(percent(averageUtilization(model, lane)), LABEL_WIDTH - 12, middle);
  });

  context.fillStyle = theme.color('--line-strong');
  context.fillRect(LABEL_WIDTH - 1, AXIS_HEIGHT, 1, lanesHeight(model.lanes));
  context.textAlign = 'left';
}

/** How busy the threads of a lane were, on average. */
function averageUtilization(model, lane) {
  const values = [...lane.threadIds].map(id => model.utilization.get(id) ?? 0);
  return values.reduce((sum, value) => sum + value, 0) / values.length;
}

/** The time axis with the marks, counted back from now. */
function paintAxis(context, theme, model, plot) {
  context.fillStyle = theme.color('--surface');
  context.fillRect(0, 0, plot.left + plot.width, AXIS_HEIGHT);
  context.fillStyle = theme.color('--line-strong');
  context.fillRect(0, AXIS_HEIGHT - 1, plot.left + plot.width, 1);

  context.fillStyle = theme.color('--text-faint');
  context.textAlign = 'left';
  context.fillText('Thread · busy', 14, AXIS_HEIGHT / 2);

  const ticks = timeTicks(model.view, model.windowUs);
  ticks.forEach((tick, index) => {
    const x = Math.round(toX(tick.us, model.view, plot));
    context.fillStyle = theme.color('--text-muted');
    context.textAlign = index === ticks.length - 1 && tick.label === 'now' ? 'right' : 'left';
    context.fillText(tick.label, context.textAlign === 'right' ? x - 5 : x + 5, AXIS_HEIGHT / 2);
  });

  context.textAlign = 'left';
}

/**
 * Makes a path of a rectangle with rounded corners.
 *
 * @param {CanvasRenderingContext2D} context The context.
 * @param {number} x The left edge.
 * @param {number} y The top edge.
 * @param {number} width The width.
 * @param {number} height The height.
 * @param {number} radius The radius of the corners, reduced for small rectangles.
 */
function roundedRect(context, x, y, width, height, radius) {
  context.beginPath();
  const corner = Math.min(radius, width / 2, height / 2);
  context.moveTo(x + corner, y);
  context.arcTo(x + width, y, x + width, y + height, corner);
  context.arcTo(x + width, y + height, x, y + height, corner);
  context.arcTo(x, y + height, x, y, corner);
  context.arcTo(x, y, x + width, y, corner);
  context.closePath();
}
