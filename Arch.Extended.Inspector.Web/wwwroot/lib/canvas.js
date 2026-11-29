/**
 * Setting up a canvas for drawing: sharp on screens with a high pixel density, and with the colors of the current theme.
 * Shared by every view that paints on a canvas.
 */

/** The font of the labels of charts. */
export const CHART_FONT = '11px Inter Variable, system-ui, sans-serif';

/**
 * Sizes a canvas for a picture and prepares it for drawing in css pixels.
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
