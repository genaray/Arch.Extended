/** A button that opens a short list of actions. It manages its own open state, it is built once and not with every update of the page. */

import { h } from './dom.js';
import { icon } from './icons.js';

/**
 * Builds the menu. Escape and a click elsewhere close it, the arrow keys move between the items.
 *
 * @param {object} options
 * @param {string} options.label The text of the button.
 * @param {string} options.iconName The icon of the button, see icon.
 * @param {{ label: string, hint?: string, run: () => void }[]} options.items The actions.
 * @returns {HTMLElement} The element to put into the page.
 */
export function createMenu({ label, iconName, items }) {
  const button = h('button', { class: 'btn', type: 'button', 'aria-haspopup': 'menu', 'aria-expanded': 'false', 'data-popover-toggle': true }, icon(iconName), label);
  const list = h('div', { class: 'popover menu', role: 'menu', 'aria-label': label, hidden: true });
  const element = h('div', { class: 'popover-anchor menu-anchor' }, button, list);

  const entries = items.map(item => h('button', {
    class: 'menu-item',
    type: 'button',
    role: 'menuitem',
    onClick: () => { close(); item.run(); }
  }, h('span', {}, item.label), item.hint ? h('span', { class: 'faint' }, item.hint) : null));
  list.append(...entries);

  function open() {
    list.hidden = false;
    button.setAttribute('aria-expanded', 'true');
    entries[0].focus();
  }

  function close() {
    list.hidden = true;
    button.setAttribute('aria-expanded', 'false');
  }

  button.addEventListener('click', () => (list.hidden ? open() : close()));
  list.addEventListener('keydown', event => onKey(event, entries, close, button));
  document.addEventListener('pointerdown', event => {
    if (!list.hidden && !element.contains(event.target)) {
      close();
    }
  }, true);

  return element;
}

/**
 * Closes the menu on Escape and moves the focus between the items with the arrow keys, wrapping around.
 *
 * @param {KeyboardEvent} event The key press inside of the list.
 * @param {HTMLElement[]} entries The items.
 * @param {() => void} close Closes the list.
 * @param {HTMLElement} button The button that opens the list, which gets the focus back.
 */
function onKey(event, entries, close, button) {
  if (event.key === 'Escape') {
    close();
    button.focus();
    return;
  }

  const step = { ArrowDown: 1, ArrowUp: -1 }[event.key];
  if (step) {
    event.preventDefault();
    const index = entries.indexOf(document.activeElement);
    entries[(index + step + entries.length) % entries.length].focus();
  }
}
