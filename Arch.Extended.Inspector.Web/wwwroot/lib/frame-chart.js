/**
 * The chart of the latest frames: one bar for every frame. The colored part is what the systems did, the grey part is the rest of the frame,
 * a red cap marks a hitch, and a click on a bar selects the frame. It shares the canvas helpers of charts.js.
 */

import { h } from './dom.js';
import { barLayout, clock, frameAt, niceTicks } from './chart-math.js';
import { FALLBACK_WIDTH, HEADROOM, paintDashedLine, paintTimeAxis, paintValueAxis } from './charts.js';
import { ms } from './format.js';
import { FRAME_BUDGET_MS, OUTSIDE_SYSTEMS, breakdown, frameStats, isHitch } from './health.js';
import { CHART_FONT, prepareCanvas, vizColor, vizVar } from './theme.js';

const FRAME_PADDING = { top: 10, right: 12, bottom: 24, left: 52 };
const FRAME_TIME_LABELS = 4;
const HITCH_CAP_HEIGHT = 3;
const HOVER_OUTLINE_WIDTH = 1.5;

// The page is built again every time the game reports, so the element is replaced all the time. The frame under the pointer is kept at module level,
// so the highlight and the tooltip survive that.
let hoveredFrame = null;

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
    paintFrames(canvas, element.clientWidth || FALLBACK_WIDTH, model, hoveredFrame);
    describeFrame(tooltip, element, model, hoveredFrame);
  };

  canvas.addEventListener('pointermove', event => {
    const bounds = canvas.getBoundingClientRect();
    hoveredFrame = frameAt(event.clientX - bounds.left, frames.times.length, framePlot(bounds.width));
    draw();
  });
  canvas.addEventListener('pointerleave', () => {
    hoveredFrame = null;
    draw();
  });
  canvas.addEventListener('click', () => {
    if (hoveredFrame !== null) {
      onSelect(hoveredFrame);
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
function framePlot(width) {
  return { left: FRAME_PADDING.left, width: Math.max(1, width - FRAME_PADDING.left - FRAME_PADDING.right) };
}

/**
 * Paints the whole chart. The canvas is cleared by resizing it, so every call draws everything.
 *
 * @param {HTMLCanvasElement} canvas The canvas of the chart.
 * @param {number} width The width in css pixels.
 * @param {{ frames: object, height: number, median: number }} model What to draw.
 * @param {number|null} hover The frame under the pointer.
 */
function paintFrames(canvas, width, { frames, height, median }, hover) {
  const { context, styles, color } = prepareCanvas(canvas, width, height);
  const plot = framePlot(width);
  const area = { top: FRAME_PADDING.top, height: height - FRAME_PADDING.top - FRAME_PADDING.bottom };
  const { ticks, top } = niceTicks(Math.max(...frames.intervalMs, FRAME_BUDGET_MS) * HEADROOM);
  const y = value => area.top + area.height - (value / top) * area.height;
  const step = plot.width / frames.times.length;

  context.font = CHART_FONT;
  paintValueAxis(context, color, ticks, ms, { left: plot.left, width: plot.width, y });
  paintTimeAxis(context, color, frames.times, FRAME_TIME_LABELS, { x: index => plot.left + (index + 0.5) * step, bottom: area.top + area.height });
  paintBars(context, styles, color, { frames, plot, y, median, hover });
  paintDashedLine(context, color, plot.left, plot.left + plot.width, y(FRAME_BUDGET_MS));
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

/**
 * Fills the tooltip for the frame under the pointer and puts it next to the bar, or hides it.
 *
 * @param {HTMLElement} tooltip The tooltip.
 * @param {HTMLElement} element The element of the chart, which the tooltip stays inside of.
 * @param {{ frames: object, median: number }} model What is drawn.
 * @param {number|null} index The frame under the pointer.
 */
function describeFrame(tooltip, element, { frames, median }, index) {
  tooltip.hidden = index === null;
  if (index === null) {
    return;
  }

  const interval = frames.intervalMs[index];
  const step = framePlot(element.clientWidth || FALLBACK_WIDTH).width / frames.times.length;

  tooltip.replaceChildren(
    h('div', { class: 'chart-tooltip-time' }, `${clock(frames.times[index])} · ${ms(interval)}${isHitch(interval, median) ? ' · hitch' : ''}`),
    ...breakdown(frames, index).map(part => h('div', { class: 'chart-tooltip-row' },
      h('span', { class: 'swatch', style: { background: part.name === OUTSIDE_SYSTEMS ? 'var(--surface-hover)' : vizVar(part.name) } }),
      part.name,
      h('strong', {}, ms(part.ms)))),
    frames.startUs[index] === null ? h('div', { class: 'faint' }, 'Older than the timeline reaches') : h('div', { class: 'faint' }, 'Click to see it in the timeline'));

  const room = element.clientWidth - tooltip.offsetWidth - 8;
  tooltip.style.left = `${Math.max(8, Math.min(FRAME_PADDING.left + (index + 0.5) * step + 14, room))}px`;
  tooltip.style.top = '8px';
}
