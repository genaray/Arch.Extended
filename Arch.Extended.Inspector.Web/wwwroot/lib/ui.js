/**
 * The parts every view is built from: panels, key figures, badges, choices, tabs, notes and the small things that tell the user what happened.
 * A view decides what to show, these decide how it looks and behaves. Tables are in table.js.
 */

import { h } from './dom.js';
import { icon } from './icons.js';
import { sparkline } from './charts.js';

const TOAST_MS = 1600;

// A trend of a few values says nothing yet, it only draws a stray line.
const MIN_TREND_POINTS = 8;

// ---- Panels and figures ----------------------------------------------------------------------------

/**
 * A panel: a titled box. Panels that hold a table or a chart are flush, so the content reaches the edges.
 *
 * @param {object} options
 * @param {string} options.title The title of the panel.
 * @param {string} [options.hint] The line below the title.
 * @param {Node|Node[]} [options.actions] What is shown in the header, for example buttons.
 * @param {boolean} [options.flush=false] Whether the content reaches the edges of the panel.
 * @param {...*} children The content.
 * @returns {HTMLElement} The panel.
 */
export function section({ title, hint, actions, flush = false }, ...children) {
  const id = `panel-${title.toLowerCase().replace(/[^a-z0-9]+/g, '-')}`;

  return h('section', { class: 'panel', 'aria-labelledby': id },
    h('header', { class: 'panel-head' },
      h('div', { class: 'panel-titles' },
        h('h2', { class: 'panel-title', id }, title),
        hint ? h('p', { class: 'panel-subtitle' }, hint) : null),
      actions ? h('div', { class: 'panel-actions' }, actions) : null),
    h('div', { class: flush ? 'panel-body panel-body--flush' : 'panel-body' }, ...children));
}

/**
 * One key figure as a card, with an optional trend.
 *
 * @param {object} options
 * @param {string} options.label What the figure is.
 * @param {string} options.value The figure.
 * @param {string} options.detail A line of context below it.
 * @param {number[]} [options.trend] The figure over time. It is only drawn once there are enough values to say something.
 * @returns {HTMLElement} The card.
 */
export function kpi({ label, value, detail, trend }) {
  return h('div', { class: 'card' },
    h('div', { class: 'card-label' }, label),
    h('div', { class: 'card-value' }, value),
    h('div', { class: 'card-detail' }, detail),
    trend ? sparkline(trend.length >= MIN_TREND_POINTS ? trend : []) : null);
}

/**
 * A small label with a color for what it means.
 *
 * @param {string} text The text.
 * @param {'ok'|'warn'|'danger'|'info'} tone The meaning.
 * @param {object} [options]
 * @param {boolean} [options.dot=false] Whether a colored dot comes before the text.
 * @returns {HTMLElement} The badge.
 */
export function badge(text, tone, { dot = false } = {}) {
  return h('span', { class: 'badge', 'data-tone': tone }, dot ? h('span', { class: 'status-dot' }) : null, text);
}

/**
 * A short remark with an icon.
 *
 * @param {'warn'|'muted'} tone The meaning.
 * @param {string|null} iconName The icon in front of the text, none for null.
 * @param {string} text The remark.
 * @param {string} [title] More about it, shown on hover.
 * @returns {HTMLElement} The remark.
 */
export function note(tone, iconName, text, title) {
  return h('span', { class: 'note', 'data-tone': tone, title }, iconName ? icon(iconName) : null, text);
}

/**
 * A message above the content of a panel.
 *
 * @param {'warn'|'danger'} tone The meaning.
 * @param {string} text The message.
 * @returns {HTMLElement} The banner.
 */
export function banner(tone, text) {
  return h('div', { class: 'banner', 'data-tone': tone, role: 'status' }, icon('warning'), text);
}

/**
 * What is shown in place of content that is not there, with an icon.
 *
 * @param {string} text What to say.
 * @param {string} [iconName] The icon above it.
 * @returns {HTMLElement} The message.
 */
export function emptyState(text, iconName) {
  return h('div', { class: 'empty' }, iconName ? icon(iconName) : null, h('p', {}, text));
}

/**
 * What a view shows in place of live data while a saved snapshot is shown, which has none of it.
 *
 * @param {string} what What the live data is, in plural: 'Metrics'.
 * @returns {HTMLElement} The panel.
 */
export function snapshotNotice(what) {
  return section({ title: what }, emptyState(`${what} are live values of the running game. A saved snapshot does not contain them.`, 'info'));
}

// ---- Choices ---------------------------------------------------------------------------------------

/**
 * A small button that is either on or off, and says so with aria-pressed.
 *
 * @param {object} options
 * @param {boolean} options.pressed Whether it is on.
 * @param {() => void} options.onClick Called when the button is pressed.
 * @param {string} [options.title] Says what it does, shown on hover.
 * @param {...*} children The content of the button.
 * @returns {HTMLElement} The button.
 */
export function toggleButton({ pressed, onClick, title }, ...children) {
  return h('button', { class: 'btn btn--sm', type: 'button', 'aria-pressed': String(pressed), title, onClick }, ...children);
}

/**
 * A choice of exactly one option, as a radio group: arrow keys move the choice. For a switch between two or three ways to look at the same thing.
 *
 * @param {object} options
 * @param {string} options.label What is chosen, for screen readers.
 * @param {{ value: *, label: string }[]} options.options The choices.
 * @param {*} options.value The chosen value.
 * @param {(value: *) => void} options.onChange Called with the value of the new choice.
 * @returns {HTMLElement} The control.
 */
export function segmented({ label, options, value, onChange }) {
  const onKeydown = arrowKeys(options, value, onChange);

  return h('div', { class: 'segmented', role: 'radiogroup', 'aria-label': label },
    options.map(option => {
      const selected = option.value === value;
      return h('button', {
        class: 'segment',
        role: 'radio',
        type: 'button',
        'aria-checked': String(selected),
        tabindex: selected ? 0 : -1,
        'data-focus-key': `segment-${label}-${option.value}`,
        onClick: () => onChange(option.value),
        onKeydown
      }, option.label);
    }));
}

/**
 * Tabs: parts of a page of which one is shown at a time. The part itself is up to the view, the tabs only tell which one is chosen.
 *
 * @param {object} options
 * @param {string} options.label What is chosen, for screen readers.
 * @param {{ value: *, label: string, count?: number }[]} options.options The tabs. A count says how much there is to see in a part.
 * @param {*} options.value The chosen value.
 * @param {(value: *) => void} options.onChange Called with the value of the new choice.
 * @returns {HTMLElement} The tab list.
 */
export function tabs({ label, options, value, onChange }) {
  const onKeydown = arrowKeys(options, value, onChange);

  return h('div', { class: 'tabs', role: 'tablist', 'aria-label': label },
    options.map(option => {
      const selected = option.value === value;
      return h('button', {
        class: 'tab',
        role: 'tab',
        type: 'button',
        'aria-selected': String(selected),
        tabindex: selected ? 0 : -1,
        'data-focus-key': `tab-${label}-${option.value}`,
        onClick: () => onChange(option.value),
        onKeydown
      }, option.label, option.count === undefined ? null : h('span', { class: 'tab-count' }, option.count));
    }));
}

/**
 * Makes the arrow keys move the choice of a group of options. Left and up choose the previous option, right and down the next.
 *
 * @param {{ value: * }[]} options The options.
 * @param {*} value The chosen value.
 * @param {(value: *) => void} onChange Called with the value of the new choice.
 * @returns {(event: KeyboardEvent) => void} The key listener.
 */
function arrowKeys(options, value, onChange) {
  return event => {
    const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
    if (step) {
      event.preventDefault();
      onChange(neighbour(options, value, step).value);
    }
  };
}

/**
 * The option an arrow key moves to from the chosen one, wrapping around.
 *
 * @param {{ value: * }[]} options The options.
 * @param {*} value The chosen value.
 * @param {number} step 1 for the next option, -1 for the one before.
 * @returns {object} The option.
 */
function neighbour(options, value, step) {
  const index = options.findIndex(option => option.value === value);
  return options[(index + step + options.length) % options.length];
}

/**
 * Adds a value to a set, or removes it if it is in there already. Used for what the user opens and closes.
 *
 * @param {Set} set The set to change.
 * @param {*} value The value to toggle.
 */
export function toggleMember(set, value) {
  if (!set.delete(value)) {
    set.add(value);
  }
}


// ---- Copying and saving ----------------------------------------------------------------------------

/**
 * A block of code with a button that copies it.
 *
 * @param {string} text The code.
 * @returns {HTMLElement} The block.
 */
export function codeBlock(text) {
  return h('div', { class: 'code' }, h('pre', {}, h('code', {}, text)), copyButton(text, 'Copy code'));
}

/**
 * An icon button that copies a text.
 *
 * @param {string} text The text to copy.
 * @param {string} label What the button does, for screen readers.
 * @returns {HTMLElement} The button.
 */
export function copyButton(text, label) {
  return h('button', {
    class: 'btn btn--icon btn--quiet',
    type: 'button',
    'aria-label': label,
    title: label,
    'data-focus-key': `copy-${label}-${text.length}-${text.slice(0, 24)}`,
    onClick: () => copy(text)
  }, icon('copy'));
}

/**
 * A link that downloads a file.
 *
 * @param {string} href Where the file is.
 * @param {string} filename The name it is saved under.
 * @param {string} label The text of the link.
 * @param {boolean} [primary=false] Whether it is the main thing to do on the page.
 * @returns {HTMLElement} The link.
 */
export function downloadLink(href, filename, label, primary = false) {
  return h('a', { class: primary ? 'btn btn--primary' : 'btn', href, download: filename }, icon('download'), label);
}

/**
 * Offers a text as a file to save.
 *
 * @param {string} name The name of the file.
 * @param {string} text The content.
 * @param {string} [type='application/json'] The content type.
 */
export function saveFile(name, text, type = 'application/json') {
  const link = h('a', { href: URL.createObjectURL(new Blob([text], { type })), download: name });
  document.body.append(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(link.href);
}

/**
 * Copies a text and says so.
 *
 * @param {string} text The text.
 * @returns {Promise<void>} Resolves when the user was told what happened.
 */
export async function copy(text) {
  try {
    await navigator.clipboard.writeText(text);
    toast('Copied to the clipboard');
  } catch {
    toast('Copying is not allowed here, select the text instead');
  }
}

// ---- Feedback --------------------------------------------------------------------------------------

let toastTimer;

/**
 * Says something short that goes away on its own.
 *
 * @param {string} message The message.
 */
export function toast(message) {
  const element = document.getElementById('toast');
  element.textContent = message;
  element.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { element.hidden = true; }, TOAST_MS);
}
