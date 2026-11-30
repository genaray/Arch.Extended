/**
 * The charts: the small ones made of html and svg (sparkline, meter, legend) and the chart of values over time, which paints on a canvas.
 * The arithmetic lives in chart-math.js, the colors in theme.js. The chart of the latest frames is in frame-chart.js and shares the canvas helpers at the end.
 *
 * The page is built again every time the game reports, so a canvas chart is replaced all the time. Its drawing therefore starts when the element
 * is on the page, because the canvas needs the real width of its element.
 */

import { h, svg } from './dom.js';
import { clock, highest, nearestIndex, niceTicks, sparklinePoints, stack, timeTickIndexes } from './chart-math.js';
import { CHART_FONT, prepareCanvas, vizColor, vizVar } from './theme.js';

/** The width a chart is drawn at when its element has none yet, which is before it is on the page. */
export const FALLBACK_WIDTH = 600;
/** How much room above the highest value the axis keeps, as a factor. */
export const HEADROOM = 1.05;
const AXIS_LABEL_GAP = 8;
const DASH = [5, 4];

// ---- Small charts -----------------------------------------------------------------------------

/**
 * A small line chart without axes, for how a value moved over time.
 *
 * @param {number[]} values The values over time.
 * @param {object} [options]
 * @param {number} [options.width=160] The width of the drawing.
 * @param {number} [options.height=28] The height of the drawing.
 * @returns {Element} The chart, an empty placeholder if there is nothing to draw.
 */
export function sparkline(values, { width = 160, height = 28 } = {}) {
  const points = sparklinePoints(values, width, height);
  if (points.length === 0) {
    return h('div', { class: 'sparkline', 'aria-hidden': 'true' });
  }

  return svg(
    'svg',
    { class: 'sparkline', viewBox: `0 0 ${width} ${height}`, preserveAspectRatio: 'none', 'aria-hidden': 'true' },
    svg('polygon', { class: 'sparkline-area', points: `0,${height} ${points.join(' ')} ${width},${height}` }),
    svg('polyline', { class: 'sparkline-line', points: points.join(' ') }));
}

/**
 * A horizontal bar for a ratio from zero to one.
 *
 * @param {number} ratio The filled share, kept between zero and one.
 * @param {object} [options]
 * @param {string} [options.tone] The color: 'warn' or 'danger', the default for none.
 * @returns {HTMLElement} The bar.
 */
export function meter(ratio, { tone } = {}) {
  const width = `${Math.max(0, Math.min(1, ratio)) * 100}%`;
  return h('span', { class: 'meter', 'aria-hidden': 'true' }, h('span', { class: 'meter-fill', 'data-tone': tone, style: { width } }));
}

/**
 * The names of the series of a chart, each next to its color.
 *
 * @param {{ name: string }[]} series The series. Their color follows their name.
 * @returns {HTMLElement} The legend.
 */
export function legend(series) {
  return h('ul', { class: 'legend legend--below' }, series.map(item =>
    h('li', { class: 'legend-item' }, h('span', { class: 'swatch', style: { background: vizVar(item.name) } }), item.name)));
}

// ---- Values over time -------------------------------------------------------------------------

const CHART_PADDING = { left: 52, right: 12, top: 12, bottom: 26 };
const CHART_HEIGHT = 220;
const NARROW_CHART_WIDTH = 480;
const NARROW_TIME_LABELS = 3;
const WIDE_TIME_LABELS = 5;
const MARKER_LABEL_HEIGHT = 16;
const MARKER_LABEL_PADDING = 10;
const MARKER_LABEL_ALPHA = 0.9;
const HOVER_DOT_RADIUS = 3.5;
const STACKED_ALPHA = 0.82;
const LINE_WIDTH = 1.75;
const FILL_FADE_START = '55';
const FILL_FADE_END = '00';

/**
 * A chart of how values changed over time, with a grid, labels and a tooltip that follows the pointer.
 *
 * @param {object} options
 * @param {number[]} options.times When each value was taken, in milliseconds since 1970. All series have one value per time.
 * @param {{ name: string, values: number[] }[]} options.series The lines. Their color follows their name.
 * @param {boolean} [options.stacked=false] Whether the series are added up, so the chart shows the sum and how it is made of.
 * @param {(value: number) => string} [options.format] Writes a value for the axis and the tooltip.
 * @param {{ value: number, label: string }} [options.marker] A dashed line, for example a budget.
 * @param {number} [options.height] The height in pixels.
 * @param {string} [options.label] What the chart shows, for screen readers.
 * @returns {HTMLElement} The chart, or a note that data is still being collected if there are fewer than two times.
 */
export function timeChart({ times, series, stacked = false, format = String, marker, height = CHART_HEIGHT, label }) {
  const canvas = h('canvas', { role: 'img', 'aria-label': label ?? 'Chart', style: { height: `${height}px` } });
  const tooltip = h('div', { class: 'chart-tooltip', hidden: true });
  const element = h('div', { class: 'chart' }, canvas, tooltip);

  if (times.length < 2) {
    return h('p', { class: 'empty' }, 'Collecting data…');
  }

  const model = { times, series, stacked, format, marker, height };
  let hover = null;

  const draw = () => paintTimeChart(canvas, element.clientWidth || FALLBACK_WIDTH, model, hover);
  canvas.addEventListener('mousemove', event => {
    const bounds = canvas.getBoundingClientRect();
    const plotWidth = bounds.width - CHART_PADDING.left - CHART_PADDING.right;
    hover = nearestIndex(times.length, (event.clientX - bounds.left - CHART_PADDING.left) / plotWidth);
    draw();
    describeTime(tooltip, element, model, hover, event.clientX - bounds.left, event.clientY - bounds.top);
  });
  canvas.addEventListener('mouseleave', () => {
    hover = null;
    tooltip.hidden = true;
    draw();
  });
  requestAnimationFrame(draw);

  return element;
}

/**
 * Paints the whole chart. The canvas is cleared by resizing it, so every call draws everything.
 *
 * @param {HTMLCanvasElement} canvas The canvas of the chart.
 * @param {number} width The width in css pixels.
 * @param {object} model The chart model, see timeChart.
 * @param {number|null} hover The index of the time under the pointer, if any.
 */
function paintTimeChart(canvas, width, { times, series, stacked, format, marker, height }, hover) {
  const { context, styles, color } = prepareCanvas(canvas, width, height);
  const plot = { x: CHART_PADDING.left, y: CHART_PADDING.top, w: width - CHART_PADDING.left - CHART_PADDING.right, h: height - CHART_PADDING.top - CHART_PADDING.bottom };
  const values = series.map(item => item.values);
  const { ticks, top } = niceTicks(Math.max(highest(values, stacked), marker?.value ?? 0) * HEADROOM);
  const scale = {
    plot,
    x: index => plot.x + (index / (times.length - 1)) * plot.w,
    y: value => plot.y + plot.h - (value / top) * plot.h
  };

  context.font = CHART_FONT;
  paintValueAxis(context, color, ticks, format, { left: plot.x, width: plot.w, y: scale.y });
  paintTimeAxis(context, color, times, width < NARROW_CHART_WIDTH ? NARROW_TIME_LABELS : WIDE_TIME_LABELS, { x: scale.x, bottom: plot.y + plot.h });

  const bands = stacked ? stack(values) : values.map(row => row.map(value => ({ bottom: 0, top: value })));
  bands.forEach((band, seriesIndex) => paintSeries(context, band, vizColor(series[seriesIndex].name, styles), stacked, scale));

  if (marker) {
    paintMarker(context, color, marker, scale);
  }

  if (hover !== null) {
    paintHover(context, styles, color, series, bands, hover, scale);
  }
}

/** Paints one series: a stacked one as a filled band, any other as a line over a fading area. */
function paintSeries(context, band, color, stacked, { plot, x, y }) {
  context.beginPath();
  band.forEach((point, index) => (index === 0 ? context.moveTo(x(index), y(point.top)) : context.lineTo(x(index), y(point.top))));

  if (stacked) {
    for (let index = band.length - 1; index >= 0; index--) {
      context.lineTo(x(index), y(band[index].bottom));
    }

    context.closePath();
    context.fillStyle = color;
    context.globalAlpha = STACKED_ALPHA;
    context.fill();
    context.globalAlpha = 1;
    return;
  }

  context.strokeStyle = color;
  context.lineWidth = LINE_WIDTH;
  context.lineJoin = 'round';
  context.stroke();

  const gradient = context.createLinearGradient(0, plot.y, 0, plot.y + plot.h);
  gradient.addColorStop(0, `${color}${FILL_FADE_START}`);
  gradient.addColorStop(1, `${color}${FILL_FADE_END}`);
  context.lineTo(x(band.length - 1), y(0));
  context.lineTo(x(0), y(0));
  context.closePath();
  context.fillStyle = gradient;
  context.fill();
}

/** A dashed line across the plot with its label at the right end. */
function paintMarker(context, color, marker, { plot, y }) {
  const lineY = y(marker.value);
  paintDashedLine(context, color, plot.x, plot.x + plot.w, lineY);

  context.textAlign = 'right';
  context.textBaseline = 'bottom';
  const labelWidth = context.measureText(marker.label).width + MARKER_LABEL_PADDING;
  context.fillStyle = color('--surface');
  context.globalAlpha = MARKER_LABEL_ALPHA;
  context.fillRect(plot.x + plot.w - labelWidth - 2, lineY - MARKER_LABEL_HEIGHT - 1, labelWidth, MARKER_LABEL_HEIGHT);
  context.globalAlpha = 1;
  context.fillStyle = color('--danger');
  context.fillText(marker.label, plot.x + plot.w - 7, lineY - 4);
}

/** A vertical line at the time under the pointer, and a dot on every series. */
function paintHover(context, styles, color, series, bands, hover, { plot, x, y }) {
  context.fillStyle = color('--text-faint');
  context.fillRect(Math.round(x(hover)), plot.y, 1, plot.h);
  bands.forEach((band, seriesIndex) => {
    context.fillStyle = vizColor(series[seriesIndex].name, styles);
    context.beginPath();
    context.arc(x(hover), y(band[hover].top), HOVER_DOT_RADIUS, 0, Math.PI * 2);
    context.fill();
  });
}

/** Shows the values at one time next to the pointer, kept inside of the chart. */
function describeTime(tooltip, element, { times, series, stacked, format }, index, left, top) {
  const rows = series.map(item => ({ name: item.name, value: item.values[index] })).filter(row => row.value > 0 || !stacked);
  const total = series.reduce((sum, item) => sum + item.values[index], 0);

  tooltip.replaceChildren(
    h('div', { class: 'chart-tooltip-time' }, clock(times[index])),
    ...rows.map(row => h('div', { class: 'chart-tooltip-row' },
      h('span', { class: 'swatch', style: { background: vizVar(row.name) } }),
      row.name,
      h('strong', {}, format(row.value)))),
    stacked && series.length > 1 ? h('div', { class: 'chart-tooltip-row' }, 'Total', h('strong', {}, format(total))) : null);

  tooltip.hidden = false;
  const room = element.clientWidth - tooltip.offsetWidth - 8;
  tooltip.style.left = `${Math.max(8, Math.min(left + 14, room))}px`;
  tooltip.style.top = `${Math.max(4, top - tooltip.offsetHeight - 10)}px`;
}

// ---- Shared by the canvas charts, also by the frame chart ---------------------------------------

/** The horizontal grid lines with the value of each at their left. */
export function paintValueAxis(context, color, ticks, format, { left, width, y }) {
  context.textBaseline = 'middle';
  context.textAlign = 'right';
  for (const tick of ticks) {
    context.fillStyle = color('--line');
    context.fillRect(left, Math.round(y(tick)), width, 1);
    context.fillStyle = color('--text-faint');
    context.fillText(format(tick), left - AXIS_LABEL_GAP, y(tick));
  }
}

/** The times below the plot. The first label is aligned to the left and the last one to the right, so none is cut off. */
export function paintTimeAxis(context, color, times, labels, { x, bottom }) {
  context.textBaseline = 'top';
  for (const index of timeTickIndexes(times.length, labels)) {
    context.fillStyle = color('--text-faint');
    context.textAlign = index === 0 ? 'left' : index === times.length - 1 ? 'right' : 'center';
    context.fillText(clock(times[index]), x(index), bottom + AXIS_LABEL_GAP);
  }
}

/** A dashed line in the color of danger, for a budget. */
export function paintDashedLine(context, color, fromX, toX, y) {
  context.setLineDash(DASH);
  context.strokeStyle = color('--danger');
  context.lineWidth = 1;
  context.beginPath();
  context.moveTo(fromX, y);
  context.lineTo(toX, y);
  context.stroke();
  context.setLineDash([]);
}
