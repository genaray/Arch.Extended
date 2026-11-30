/**
 * Theme and colors: light or dark, the colors systems and components get, and how a canvas is painted with them.
 *
 * The theme choice is 'system' (follow the operating system), 'dark' or 'light' and is remembered. A link can force a theme for the page
 * it opens with ?theme=dark or ?theme=light, which is not remembered. The hues of the palette belong to the theme, so they are read from the style sheet.
 */

const STORAGE_KEY = 'arch-inspector-theme';
const CHOICES = ['system', 'dark', 'light'];

/** The font of the labels of charts. */
export const CHART_FONT = '11px Inter Variable, system-ui, sans-serif';

/** The amount of colors in the palette, as many as the style sheet defines. */
export const PALETTE_SIZE = 8;

const slots = new Map();
let media = null;
let listener = () => {};

// ---- The choice of the theme ------------------------------------------------------------------

/**
 * What the user chose, or what a link forced.
 *
 * @returns {'system'|'dark'|'light'} The choice.
 */
export function currentChoice() {
  const forced = new URLSearchParams(location.search).get('theme');
  if (forced === 'dark' || forced === 'light') {
    return forced;
  }

  const stored = localStorage.getItem(STORAGE_KEY);
  return CHOICES.includes(stored) ? stored : 'system';
}

/**
 * Applies the theme now and whenever the operating system changes its mind.
 *
 * @param {() => void} onChange Called after the theme was applied, so the page can paint again with the new colors.
 */
export function initTheme(onChange) {
  listener = onChange;
  apply();
  prefersLight().addEventListener('change', () => currentChoice() === 'system' && apply());
}

/** Moves on to the next choice. A theme that a link forced is dropped from the address, the user's choice counts from now on. */
export function cycleTheme() {
  const url = new URL(location.href);
  const choice = currentChoice();
  url.searchParams.delete('theme');
  history.replaceState(null, '', url);
  localStorage.setItem(STORAGE_KEY, CHOICES[(CHOICES.indexOf(choice) + 1) % CHOICES.length]);
  apply();
}

/** The operating system's preference. It is looked up on first use, so this module can be loaded where there is no window. */
function prefersLight() {
  media ??= window.matchMedia('(prefers-color-scheme: light)');
  return media;
}

/** Puts the theme on the page and tells the listener. */
function apply() {
  const choice = currentChoice();
  document.documentElement.dataset.theme = choice === 'system' ? (prefersLight().matches ? 'light' : 'dark') : choice;
  listener();
}

// ---- The palette ------------------------------------------------------------------------------

/**
 * The slot of a name, from 1 to PALETTE_SIZE. Names get their slot in the order they are first seen, so up to eight names never share
 * a color, and a name keeps its color everywhere for as long as the page is open.
 *
 * @param {string} name The name of a system or component.
 * @returns {number} The slot.
 */
export function paletteSlot(name) {
  let slot = slots.get(name);
  if (slot === undefined) {
    slot = (slots.size % PALETTE_SIZE) + 1;
    slots.set(name, slot);
  }

  return slot;
}

/** Forgets all slots. Meant for tests. */
export function resetPalette() {
  slots.clear();
}

/**
 * A css value that follows the current theme, for html and svg.
 *
 * @param {string} name The name of a system or component.
 * @returns {string} A css var() expression.
 */
export function vizVar(name) {
  return `var(--viz-${paletteSlot(name)})`;
}

/**
 * A resolved color, for canvas, which can not use css variables.
 *
 * @param {string} name The name of a system or component.
 * @param {CSSStyleDeclaration} styles The computed style of the page, see prepareCanvas.
 * @returns {string} The color.
 */
export function vizColor(name, styles) {
  return styles.getPropertyValue(`--viz-${paletteSlot(name)}`).trim();
}

// ---- Painting ---------------------------------------------------------------------------------

/**
 * Sizes a canvas for a picture and prepares it for drawing in css pixels: sharp on screens with a high pixel density.
 * Setting the size clears the canvas, so call it at the start of every painting.
 *
 * @param {HTMLCanvasElement} canvas The canvas to draw on.
 * @param {number} width The width of the picture in css pixels.
 * @param {number} height The height of the picture in css pixels.
 * @returns {{ context: CanvasRenderingContext2D, styles: CSSStyleDeclaration, color: (name: string) => string }}
 *   The drawing context, scaled to the pixel density, the computed style of the page, and a function that resolves a css custom
 *   property such as '--line' to its color, which a canvas can not do by itself.
 */
export function prepareCanvas(canvas, width, height) {
  const ratio = window.devicePixelRatio || 1;
  canvas.width = width * ratio;
  canvas.height = height * ratio;

  const context = canvas.getContext('2d');
  context.scale(ratio, ratio);

  const styles = getComputedStyle(document.documentElement);
  return { context, styles, color: name => styles.getPropertyValue(name).trim() };
}
