/**
 * The frame around the views: sidebar, top bar, status and tools. It is built once and updated in place,
 * so the keyboard focus stays where the user put it while the numbers change.
 */

import { h, replace } from './lib/dom.js';
import { icon } from './lib/icons.js';
import { createMenu } from './lib/menu.js';

/** The icon that stands for each choice of theme. */
const THEME_ICONS = { system: 'monitor', dark: 'moon', light: 'sun' };
const STATUS_TEXT = { live: 'Live', paused: 'Paused', offline: 'Offline' };
const SIDEBAR_KEY = 'arch-inspector-sidebar';

/**
 * Builds the shell.
 *
 * @param {{ id: string, title: string, subtitle: string, group: string, icon: string }[]} views The views, in the order of the sidebar.
 * @param {object} handlers
 * @param {() => void} handlers.onTogglePause Called when the pause button is pressed.
 * @param {() => void} handlers.onCycleTheme Called when the theme button is pressed.
 * @param {() => void} handlers.onSearch Called when the search button is pressed, which opens the command palette.
 * @param {{ label: string, hint?: string, run: () => void }[]} handlers.shareItems The items of the menu with which the state is saved, opened and copied.
 * @returns {{ element: HTMLElement, content: HTMLElement, update: (status: { view: object, findings: number, connected: boolean, paused: boolean, themeChoice: string, worldId: number|null }) => void }}
 *   The element to put into the page, the element the view goes into, and a function that updates everything that changes.
 */
export function createShell(views, handlers) {
  const items = new Map(views.map(view => [view.id, createNavItem(view)]));
  const title = h('h1', { id: 'page-title' });
  const subtitle = h('p', { class: 'page-subtitle' });
  const status = h('div', { class: 'status', role: 'status' });
  const pause = h('button', { class: 'btn', type: 'button', onClick: handlers.onTogglePause });
  const theme = h('button', { class: 'btn btn--icon btn--quiet', type: 'button', onClick: handlers.onCycleTheme });
  const collapse = h('button', { class: 'btn btn--quiet', type: 'button', 'aria-label': 'Collapse the sidebar', onClick: () => toggleSidebar(element) },
    icon('sidebar'), h('span', { class: 'collapse-text' }, 'Collapse'));
  const content = h('main', { id: 'view', class: 'content', tabindex: -1, 'aria-labelledby': 'page-title' });

  const groups = [...new Set(views.map(view => view.group))].map(group =>
    h('div', { class: 'nav-group' },
      h('div', { class: 'nav-label' }, group),
      views.filter(view => view.group === group).map(view => items.get(view.id).link)));

  const element = h('div', { class: 'app', 'data-collapsed': localStorage.getItem(SIDEBAR_KEY) === 'true' },
    h('aside', { class: 'sidebar' },
      h('a', { class: 'brand', href: `#${views[0].id}`, 'aria-label': 'Arch Inspector, to the overview' },
        h('img', { class: 'brand-mark', src: '/brand/arch-mark.png', alt: '' }),
        h('span', { class: 'brand-text' },
          h('img', { class: 'brand-wordmark', src: '/brand/arch-wordmark.png', alt: 'Arch' }),
          h('span', { class: 'brand-product' }, 'Inspector'))),
      h('nav', { class: 'nav', 'aria-label': 'Views' }, groups),
      h('div', { class: 'sidebar-footer' }, status, collapse)),
    h('div', { class: 'main' },
      h('header', { class: 'topbar' },
        h('div', { class: 'page-title' }, title, subtitle),
        h('div', { class: 'topbar-tools' },
          h('button', { class: 'btn search-button', type: 'button', onClick: handlers.onSearch, 'aria-label': 'Open the command palette' },
            icon('search'), h('span', { class: 'search-text' }, 'Search or run a command'), h('kbd', {}, 'Ctrl K')),
          createMenu({ label: 'Share', iconName: 'download', items: handlers.shareItems }),
          pause,
          theme)),
      content));

  const update = ({ view, findings, connected, paused, themeChoice, worldId }) => {
    for (const [id, item] of items) {
      if (id === view.id) {
        item.link.setAttribute('aria-current', 'page');
      } else {
        item.link.removeAttribute('aria-current');
      }
    }

    items.get('findings').count.textContent = findings;
    items.get('findings').count.hidden = findings === 0;

    title.textContent = view.title;
    subtitle.textContent = view.subtitle;
    document.title = `${view.title} · Arch Inspector`;

    const state = !connected ? 'offline' : paused ? 'paused' : 'live';
    status.dataset.state = state;
    replace(status, h('span', { class: 'status-dot' }), h('span', { class: 'status-text' }, STATUS_TEXT[state], worldId === null ? '' : ` · world ${worldId}`));

    replace(pause, icon(paused ? 'play' : 'pause'), paused ? 'Resume' : 'Pause');
    pause.setAttribute('aria-pressed', String(paused));

    replace(theme, icon(THEME_ICONS[themeChoice]));
    theme.setAttribute('aria-label', `Theme: ${themeChoice}. Switch to the next one`);
    theme.title = `Theme: ${themeChoice}`;
  };

  return { element, content, update };
}

/**
 * The link of a view in the sidebar. The link of the findings carries a count.
 *
 * @param {object} view The view.
 * @returns {{ link: HTMLElement, count: HTMLElement }} The link and the element with the count, which is hidden.
 */
function createNavItem(view) {
  const count = h('span', { class: 'nav-count', hidden: true });
  const link = h('a', { class: 'nav-item', href: `#${view.id}`, title: view.title },
    icon(view.icon),
    h('span', { class: 'nav-text' }, view.title),
    view.id === 'findings' ? count : null);

  return { link, count };
}

/**
 * Collapses or expands the sidebar and remembers it.
 *
 * @param {HTMLElement} element The element of the whole shell.
 */
function toggleSidebar(element) {
  const collapsed = element.dataset.collapsed !== 'true';
  element.dataset.collapsed = String(collapsed);
  localStorage.setItem(SIDEBAR_KEY, String(collapsed));
}
