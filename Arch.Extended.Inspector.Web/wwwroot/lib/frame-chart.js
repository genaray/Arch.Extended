/**
 * One bar for every frame: the colored part is what the systems did, the grey part is the rest of the frame. A click on a bar selects the frame.
 *
 * The page is built again every time the game reports, so the element is replaced all the time. The frame under the pointer is kept at module level,
 * so the highlight and the tooltip survive that.
 */

import { h } from './dom.js';
import { CHART_FONT, prepareCanvas } from './canvas.js';
import { FRAME_BUDGET_MS, OUTSIDE_SYSTEMS, barLayout, breakdown, frameAt, frameStats, isHitch } from './frames.js';
import { clock, niceTicks, timeTickIndexes } from './timeseries.js';
import { ms } from './format.js';
import { vizColor, vizVar } from './palette.js';

const PADDING = { top: 10, right: 12, bottom: 24, left: 52 };
const FALLBACK_WIDTH = 600;
const HEADROOM = 1.05;
const LABEL_GAP = 8;
const TIME_LABELS = 4;
const BUDGET_DASH = [5, 4];
const HITCH_CAP_HEIGHT = 3;
const HOVER_OUTLINE_WIDTH = 1.5;

let hovered = null;

/**
 * The chart of the latest frames.
 *
 * @param {{ times: number[], intervalMs: number[], startUs: (number|null)[], systems: object[] }} frames The frames of the state.
 * @param {object} options
 * @param {number} [options.height=260] The height in pixels.
 * @param {(index: number) => void} options.onSelect Called with the index of the frame that was clicked.
 * @returns {HTMLElement} The chart, or a note if no frame was recorded yet.
 */
export function frameChart(frames, { height = 260, onSelect }) {
  const canvas = h('canvas', { role: 'img', 'aria-label': `The last ${frames.times.length} frames, one bar for each, colored by system`, style: { height: `${height}px` } });
  const tooltip = h('div', { class: 'chart-tooltip', hidden: true });
  const element = h('div', { class: 'chart frame-chart' }, canvas, tooltip);

  if (frames.times.length === 0) {
    return h('p', { class: 'empty' }, 'No frame was recorded yet.');
  }

  const model = { frames, height, median: frameStats(frames.intervalMs).medianMs };
  const draw = () => {
    paint(canvas, element.clientWidth || FALLBACK_WIDTH, model, hovered);
    describe(tooltip, element, model, hovered);
  };

  canvas.addEventListener('pointermove', event => {
    hovered = frameAt(event.clientX - canvas.getBoundingClientRect().left, frames.times.length, plotOf(canvas.getBoundingClientRect().width));
    draw();
  });
  canvas.addEventListener('pointerleave', () => {
    hovered = null;
    draw();
  });
  canvas.addEventListener('click', () => {
    if (hovered !== null) {
      onSelect(hovered);
    }
  });

  requestAnimationFrame(draw);
  return element;
}

/**
 * The part of the chart that holds the bars.
 *
 * @param {number} width The width of the chart.
 * @returns {{ left: number, width: number }} The plot.
 */
function plotOf(width) {
  return { left: PADDING.left, width: Math.max(1, width - PADDING.left - PADDING.right) };
}

/**
 * Paints the whole chart. The canvas is cleared by resizing it, so every call draws everything.
 *
 * @param {HTMLCanvasElement} canvas The canvas of the chart.
 * @param {number} width The width in css pixels.
 * @param {{ frames: object, height: number, median: number }} model What to draw.
 * @param {number|null} hover The frame under the pointer.
 */
function paint(canvas, width, { frames, height, median }, hover) {
  const { context, styles, color } = prepareCanvas(canvas, width, height);
  const plot = plotOf(width);
  const area = { top: PADDING.top, height: height - PADDING.top - PADDING.bottom };
  const { ticks, top } = niceTicks(Math.max(...frames.intervalMs, FRAME_BUDGET_MS) * HEADROOM);
  const y = value => area.top + area.height - (value / top) * area.height;

  context.font = CHART_FONT;
  paintScale(context, color, { ticks, y, plot, width });
  paintTimes(context, color, frames.times, plot, area);
  paintBars(context, styles, color, { frames, plot, y, median, hover });
  paintBudget(context, color, plot, y);
}

/** The horizontal grid lines with the time of each at the left. */
function paintScale(context, color, { ticks, y, plot, width }) {
  context.textAlign = 'right';
  context.textBaseline = 'middle';
  for (const tick of ticks) {
    context.fillStyle = color('--line');
    context.fillRect(plot.left, Math.round(y(tick)), width - PADDING.right - plot.left, 1);
    context.fillStyle = color('--text-faint');
    context.fillText(ms(tick), plot.left - LABEL_GAP, y(tick));
  }
}

/** The times below the bars. The first label is aligned to the left and the last one to the right, so none is cut off. */
function paintTimes(context, color, times, plot, area) {
  context.textBaseline = 'top';
  const step = plot.width / times.length;
  for (const index of timeTickIndexes(times.length, TIME_LABELS)) {
    context.fillStyle = color('--text-faint');
    context.textAlign = index === 0 ? 'left' : index === times.length - 1 ? 'right' : 'center';
    context.fillText(clock(times[index]), plot.left + (index + 0.5) * step, area.top + area.height + LABEL_GAP);
  }
}

/** The systems stacked from the bottom, the rest of the frame in grey on top, and a red cap on a frame that was a hitch. */
function paintBars(context, styles, color, { frames, plot, y, median, hover }) {
  const bars = barLayout(frames.times.length, plot);

  bars.forEach((bar, index) => {
    let bottom = 0;
    for (const series of frames.systems) {
      const value = series.values[index];
      if (value > 0) {
        context.fillStyle = vizColor(series.name, styles);
        context.fillRect(bar.x, y(bottom + value), bar.width, y(bottom) - y(bottom + value));
        bottom += value;
      }
    }

    const interval = frames.intervalMs[index];
    context.fillStyle = color('--surface-hover');
    context.fillRect(bar.x, y(interval), bar.width, Math.max(0, y(bottom) - y(interval)));

    if (isHitch(interval, median)) {
      context.fillStyle = color('--danger');
      context.fillRect(bar.x, y(interval) - HITCH_CAP_HEIGHT - 1, bar.width, HITCH_CAP_HEIGHT);
    }

    if (index === hover) {
      context.strokeStyle = color('--text');
      context.lineWidth = HOVER_OUTLINE_WIDTH;
      context.strokeRect(bar.x - 0.5, y(interval) - 0.5, bar.width + 1, y(0) - y(interval) + 1);
    }
  });
}

/** The dashed line of the frame time that 60 frames per second allow. */
function paintBudget(context, color, plot, y) {
  context.setLineDash(BUDGET_DASH);
  context.strokeStyle = color('--danger');
  context.lineWidth = 1;
  context.beginPath();
  context.moveTo(plot.left, y(FRAME_BUDGET_MS));
  context.lineTo(plot.left + plot.width, y(FRAME_BUDGET_MS));
  context.stroke();
  context.setLineDash([]);
}

/**
 * Fills the tooltip for the frame under the pointer and puts it next to the bar, or hides it.
 *
 * @param {HTMLElement} tooltip The tooltip.
 * @param {HTMLElement} element The element of the chart, which the tooltip stays inside of.
 * @param {{ frames: object, median: number }} model What is drawn.
 * @param {number|null} index The frame under the pointer.
 */
function describe(tooltip, element, { frames, median }, index) {
  tooltip.hidden = index === null;
  if (index === null) {
    return;
  }

  const interval = frames.intervalMs[index];
  const step = plotOf(element.clientWidth || FALLBACK_WIDTH).width / frames.times.length;

  tooltip.replaceChildren(
    h('div', { class: 'chart-tooltip-time' }, `${clock(frames.times[index])} · ${ms(interval)}${isHitch(interval, median) ? ' · hitch' : ''}`),
    ...breakdown(frames, index).map(part => h('div', { class: 'chart-tooltip-row' },
      h('span', { class: 'swatch', style: { background: part.name === OUTSIDE_SYSTEMS ? 'var(--surface-hover)' : vizVar(part.name) } }),
      part.name,
      h('strong', {}, ms(part.ms)))),
    frames.startUs[index] === null ? h('div', { class: 'faint' }, 'Older than the timeline reaches') : h('div', { class: 'faint' }, 'Click to see it in the timeline'));

  const room = element.clientWidth - tooltip.offsetWidth - 8;
  tooltip.style.left = `${Math.max(8, Math.min(PADDING.left + (index + 0.5) * step + 14, room))}px`;
  tooltip.style.top = '8px';
}
