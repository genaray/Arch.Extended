/** The command palette as a dialog: press Ctrl+K, type what you want to do, press Enter. */

import { h, replace } from './dom.js';
import { filterCommands } from './commands.js';

/**
 * Creates the palette.
 *
 * @param {() => { label: string, hint?: string, run: () => void }[]} getCommands Returns the commands that can be run right now.
 * @returns {{ element: HTMLDialogElement, open: () => void }} The dialog to put into the page, and a function that opens it.
 */
export function createCommandPalette(getCommands) {
  const input = h('input', { class: 'palette-input', type: 'text', placeholder: 'Type a command or a component…', 'aria-label': 'Command', autocomplete: 'off', spellcheck: 'false' });
  const list = h('ul', { class: 'palette-list', role: 'listbox' });
  const dialog = h('dialog', { class: 'palette', 'aria-label': 'Command palette' }, input, list);

  let matches = [];
  let selected = 0;

  const render = () => {
    matches = filterCommands(getCommands(), input.value);
    selected = Math.min(selected, Math.max(0, matches.length - 1));
    replace(list, matches.length === 0
      ? h('li', { class: 'palette-item faint' }, 'No command matches')
      : matches.map((command, index) => h('li', {
          class: 'palette-item',
          role: 'option',
          'aria-selected': String(index === selected),
          onClick: () => run(command),
          onMousemove: () => { if (selected !== index) { selected = index; render(); } }
        }, command.label, command.hint ? h('span', { class: 'palette-hint' }, command.hint) : null)));
    list.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
  };

  const run = command => {
    dialog.close();
    command.run();
  };

  input.addEventListener('input', () => { selected = 0; render(); });
  input.addEventListener('keydown', event => {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      selected = (selected + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % Math.max(1, matches.length);
      render();
    } else if (event.key === 'Enter' && matches[selected]) {
      event.preventDefault();
      run(matches[selected]);
    }
  });
  dialog.addEventListener('click', event => {
    if (event.target === dialog) {
      dialog.close();
    }
  });

  const open = () => {
    input.value = '';
    selected = 0;
    render();
    dialog.showModal();
    input.focus();
  };

  return { element: dialog, open };
}
