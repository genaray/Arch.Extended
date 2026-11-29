/**
 * Tiny DOM helpers. Text is always added as text nodes, never as HTML, so names from the game can not inject markup.
 * Every view builds its elements with h() and svg() instead of templates.
 */

const SVG_NS = 'http://www.w3.org/2000/svg';

/**
 * Creates an element.
 * Attributes starting with 'on' are event listeners ('onClick' listens to 'click'), 'style' may be an object, true sets an empty attribute,
 * and false, null and undefined skip the attribute. Children may be nested arrays, nodes, strings and numbers; null, undefined and false are skipped.
 *
 * @param {string} tag The tag name. Use the prefix 'svg:' for svg elements, for example 'svg:rect'.
 * @param {object|null} [attrs] The attributes.
 * @param {...*} children What goes inside: nodes, texts, or arrays of them.
 * @returns {HTMLElement|SVGElement} The new element.
 */
export function h(tag, attrs = {}, ...children) {
  const isSvg = tag.startsWith('svg:');
  const element = isSvg ? document.createElementNS(SVG_NS, tag.slice(4)) : document.createElement(tag);

  for (const [name, value] of Object.entries(attrs ?? {})) {
    if (value === undefined || value === null || value === false) {
      continue;
    }

    if (name.startsWith('on')) {
      element.addEventListener(name.slice(2).toLowerCase(), value);
    } else if (name === 'style' && typeof value === 'object') {
      applyStyle(element.style, value);
    } else {
      element.setAttribute(name, value === true ? '' : String(value));
    }
  }

  append(element, children);
  return element;
}

/**
 * Creates an svg element, which needs another namespace than html elements.
 *
 * @param {string} tag The tag name without prefix, for example 'rect'.
 * @param {object|null} [attrs] The attributes, see h.
 * @param {...*} children What goes inside, see h.
 * @returns {SVGElement} The new element.
 */
export function svg(tag, attrs, ...children) {
  return h(`svg:${tag}`, attrs, ...children);
}

/**
 * Replaces all children of an element.
 *
 * @param {Element} element The element to fill.
 * @param {...*} children The new children, see h.
 */
export function replace(element, ...children) {
  element.replaceChildren();
  append(element, children);
}

/**
 * Replaces all children of an element and keeps the keyboard focus where it was, with the selection inside of a text field.
 * The dashboard is built again whenever the game reports, so without this a field would lose the focus while the user types in it.
 * An element that wants to keep its focus carries a data-focus-key, which must be the same before and after.
 *
 * @param {Element} element The element to fill.
 * @param {...*} children The new children, see h.
 */
export function replacePreservingFocus(element, ...children) {
  const active = document.activeElement;
  const key = active && element.contains(active) ? active.dataset?.focusKey : undefined;
  // Number inputs have no selection, they answer null.
  const selection = key && active.selectionStart != null ? [active.selectionStart, active.selectionEnd] : null;

  replace(element, ...children);

  if (!key) {
    return;
  }

  const next = element.querySelector(`[data-focus-key="${CSS.escape(key)}"]`);
  next?.focus({ preventScroll: true });
  if (next && selection && next.selectionStart != null) {
    next.setSelectionRange(...selection);
  }
}

/**
 * Sets what a style object says. Custom properties, like '--fill', can only be set one by one.
 *
 * @param {CSSStyleDeclaration} style The style of an element.
 * @param {object} values Property names, written the way a script does ('paddingLeft') or as custom property, and their values.
 */
function applyStyle(style, values) {
  for (const [name, value] of Object.entries(values)) {
    if (name.startsWith('--')) {
      style.setProperty(name, value);
    } else {
      style[name] = value;
    }
  }
}

/**
 * Adds children to an element, turning everything that is not a node into a text node.
 *
 * @param {Element} element The element to add to.
 * @param {Array} children The children, nested arrays are flattened.
 */
function append(element, children) {
  for (const child of children.flat(Infinity)) {
    if (child === null || child === undefined || child === false) {
      continue;
    }

    element.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
}
