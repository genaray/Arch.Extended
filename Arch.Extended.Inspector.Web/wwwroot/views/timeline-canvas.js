/**
 * The timeline as an element: draws it, shows what is under the pointer and lets the user move around.
 *
 * The page is built again every time the game reports, so the element is replaced all the time. What must outlive it is kept here, at module
 * level: where the pointer is and whether the user is dragging. The listeners that follow a drag are on the window for the same reason.
 */

import { h } from '../lib/dom.js';
import { ms } from '../lib/format.js';
import { spikeCause } from '../lib/health.js';
import { locate, spanAt, spikeAt } from '../lib/timeline-lanes.js';
import { duration, toTime } from '../lib/timeline-view.js';
import { AXIS_HEIGHT, paintTimeline, plotOf } from './timeline-paint.js';

const ZOOM_STEP = 0.8;
const DOUBLE_CLICK_ZOOM = 0.4;
const KEY_PAN_SHARE = 0.2;
const TOOLTIP_WIDTH = 300;

let shown = null;
let pointer = null;
let drag = null;
let listeningOnWindow = false;

/**
 * The timeline for a model, see paintTimeline.
 * Zooming with the wheel needs Ctrl, so that the page can still be scrolled with the pointer over the timeline.
 *
 * @param {object} model What to draw: { lanes, view, windowUs, spikes, utilization, threadNames }.
 * @param {object} handlers
 * @param {(focusUs: number, factor: number) => void} handlers.onZoom Called to zoom around a time, a factor below one zooms in.
 * @param {(deltaUs: number) => void} handlers.onPan Called to move the view in time.
 * @param {() => void} handlers.onReset Called to show the whole window again.
 * @returns {HTMLElement} The element with the canvas and its tooltip.
 */
export function timelineCanvas(model, handlers) {
  const canvas = h('canvas', {
    class: 'timeline',
    tabindex: 0,
    role: 'img',
    'aria-label': `Timeline with one lane for each of ${model.lanes.length} threads. The same numbers are in the tables below. Plus and minus zoom, the arrow keys move, 0 shows everything.`
  });
  const tooltip = h('div', { class: 'tooltip', hidden: true });
  const frame = h('div', { class: 'timeline-frame' }, canvas, tooltip);
  const instance = { canvas, tooltip, frame, model, handlers, width: 0 };

  shown = instance;
  listenOn(instance);
  installWindowListeners();

  // The canvas needs the real width of its frame, which is only known once the frame is on the page.
  requestAnimationFrame(() => {
    instance.width = frame.clientWidth || 1000;
    draw(instance);
  });

  return frame;
}

/**
 * Adds the listeners of the pointer and the keyboard to a canvas.
 *
 * @param {object} instance The timeline that was built.
 */
function listenOn(instance) {
  const { canvas } = instance;

  canvas.addEventListener('pointermove', event => {
    pointer = pointerOf(canvas, event);
    if (!drag) {
      draw(instance);
    }
  });
  canvas.addEventListener('pointerleave', () => {
    pointer = null;
    draw(instance);
  });
  canvas.addEventListener('pointerdown', event => {
    if (event.button === 0 && pointerOf(canvas, event).x > plotOf(instance.width).left) {
      drag = { x: event.clientX };
      canvas.classList.add('is-dragging');
    }
  });
  canvas.addEventListener('wheel', event => {
    if (event.ctrlKey || event.metaKey) {
      event.preventDefault();
      instance.handlers.onZoom(timeAt(instance, pointerOf(canvas, event).x), event.deltaY > 0 ? 1 / ZOOM_STEP : ZOOM_STEP);
    }
  }, { passive: false });
  canvas.addEventListener('dblclick', event => {
    instance.handlers.onZoom(timeAt(instance, pointerOf(canvas, event).x), DOUBLE_CLICK_ZOOM);
  });
  canvas.addEventListener('keydown', event => onKey(instance, event));
}

/** Follows a drag on the window, so it goes on when the pointer leaves the canvas or the canvas is replaced. Installed once. */
function installWindowListeners() {
  if (listeningOnWindow) {
    return;
  }

  listeningOnWindow = true;
  window.addEventListener('pointermove', event => {
    if (!drag || !shown) {
      return;
    }

    const { model, handlers, width } = shown;
    const lengthUs = model.view.endUs - model.view.startUs;
    handlers.onPan((-(event.clientX - drag.x) / plotOf(width).width) * lengthUs);
    drag.x = event.clientX;
  });
  window.addEventListener('pointerup', () => {
    drag = null;
    shown?.canvas.classList.remove('is-dragging');
  });
}

/**
 * Zooms with plus and minus, moves with the arrow keys and shows everything with 0.
 *
 * @param {object} instance The timeline that was built.
 * @param {KeyboardEvent} event The key press.
 */
function onKey(instance, event) {
  const { model, handlers } = instance;
  const middleUs = (model.view.startUs + model.view.endUs) / 2;
  const lengthUs = model.view.endUs - model.view.startUs;
  const actions = {
    '+': () => handlers.onZoom(middleUs, ZOOM_STEP),
    '=': () => handlers.onZoom(middleUs, ZOOM_STEP),
    '-': () => handlers.onZoom(middleUs, 1 / ZOOM_STEP),
    ArrowLeft: () => handlers.onPan(-lengthUs * KEY_PAN_SHARE),
    ArrowRight: () => handlers.onPan(lengthUs * KEY_PAN_SHARE),
    0: () => handlers.onReset()
  };

  if (actions[event.key]) {
    event.preventDefault();
    actions[event.key]();
  }
}

/**
 * The place of the pointer on the canvas.
 *
 * @param {HTMLCanvasElement} canvas The canvas.
 * @param {PointerEvent|MouseEvent} event The event.
 * @returns {{ x: number, y: number }} The coordinates from the top left corner of the canvas.
 */
function pointerOf(canvas, event) {
  const bounds = canvas.getBoundingClientRect();
  return { x: event.clientX - bounds.left, y: event.clientY - bounds.top };
}

/**
 * The time at a place on the canvas.
 *
 * @param {object} instance The timeline that was built.
 * @param {number} x The x coordinate.
 * @returns {number} The time in microseconds from the start of the window.
 */
function timeAt(instance, x) {
  return toTime(x, instance.model.view, plotOf(instance.width));
}

/** Paints the picture and updates the tooltip. Waits until the width of the element is known. */
function draw(instance) {
  if (instance.width === 0) {
    return;
  }

  paintTimeline(instance.canvas, instance.width, instance.model, pointer);
  describeUnderPointer(instance);
}

// ---- What is under the pointer ----------------------------------------------------------------

/** Shows the tooltip for what is under the pointer, or hides it. */
function describeUnderPointer(instance) {
  const { tooltip, width } = instance;
  const plot = plotOf(width);
  const found = pointer && pointer.x >= plot.left ? find(instance, plot) : null;

  tooltip.hidden = found === null;
  if (found === null) {
    return;
  }

  tooltip.replaceChildren(...found);
  tooltip.style.left = `${Math.min(pointer.x + 14, width - TOOLTIP_WIDTH)}px`;
  tooltip.style.top = `${pointer.y + 18}px`;
}

/** The lines of the tooltip, or null if there is nothing to tell. A slow run is told even if it is not the span that is hit. */
function find(instance, plot) {
  const { model } = instance;
  const place = locate(model.lanes.map(lane => ({ ...lane, top: lane.top + AXIS_HEIGHT })), pointer.y);
  if (!place) {
    return null;
  }

  const timeUs = toTime(pointer.x, model.view, plot);
  const span = spanAt(place.lane, place.row, timeUs);
  const spike = spikeAt(model.spikes, place.lane.threadIds, timeUs);
  if (!span && !spike) {
    return null;
  }

  return [
    ...(span ? spanLines(span, model, place.lane) : []),
    ...(spike ? spikeLines(spike) : [])
  ];
}

/**
 * The lines of the tooltip for a span.
 *
 * @param {object} span The span.
 * @param {object} model What is drawn.
 * @param {object} lane The lane of the span.
 * @returns {Array} The elements.
 */
function spanLines(span, model, lane) {
  const core = span.core >= 0 ? ` · core ${span.core}` : '';
  return [
    h('div', { class: 'tooltip-title' }, span.name),
    h('div', {}, `${duration(span.durationUs)} · ${duration(model.windowUs - span.startUs)} before now${core}`),
    lane.threadIds.size > 1 ? h('div', { class: 'faint' }, model.threadNames.get(span.thread)) : null
  ];
}

/**
 * The lines of the tooltip for a slow run.
 *
 * @param {object} spike The slow run.
 * @returns {HTMLElement[]} The elements.
 */
function spikeLines(spike) {
  return [
    h('div', { class: 'tooltip-alert' }, `Slow run: ${ms(spike.durationMs)}, ${spike.factor.toFixed(1)}× its usual ${ms(spike.typicalMs)}`),
    h('div', {}, `Likely cause: ${spikeCause(spike).label}`)
  ];
}
