/**
 * Light and dark theme. The choice is 'system' (follow the operating system), 'dark' or 'light' and is remembered.
 * A link can force a theme for the page it opens with ?theme=dark or ?theme=light, which is not remembered.
 */

const STORAGE_KEY = 'arch-inspector-theme';
const CHOICES = ['system', 'dark', 'light'];
const media = window.matchMedia('(prefers-color-scheme: light)');

let listener = () => {};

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
 * The theme that is shown, which for the choice 'system' is the one the operating system prefers.
 *
 * @returns {'dark'|'light'} The theme.
 */
export function resolvedTheme() {
  const choice = currentChoice();
  return choice === 'system' ? (media.matches ? 'light' : 'dark') : choice;
}

/**
 * Applies the theme now and whenever the operating system changes its mind.
 *
 * @param {() => void} onChange Called after the theme was applied, so the page can paint again with the new colors.
 */
export function initTheme(onChange) {
  listener = onChange;
  apply();
  media.addEventListener('change', () => currentChoice() === 'system' && apply());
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

/** Puts the theme on the page and tells the listener. */
function apply() {
  document.documentElement.dataset.theme = resolvedTheme();
  listener();
}
