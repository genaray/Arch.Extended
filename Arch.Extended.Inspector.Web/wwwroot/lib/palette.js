/** Colors for telling systems and components apart. The hues belong to the theme, so they are read from the style sheet. */

/** The amount of colors in the palette, as many as the style sheet defines. */
export const PALETTE_SIZE = 8;

const slots = new Map();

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
