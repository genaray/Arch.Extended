/** The command palette: what can be done, and finding it by typing. */

/**
 * Keeps the commands that contain every word of the query, the ones that start with it first. Commands that rank the same keep their order.
 *
 * @param {{ label: string, hint?: string }[]} commands The commands to choose from.
 * @param {string} query What the user typed.
 * @returns {object[]} The matching commands, all of them for an empty query.
 */
export function filterCommands(commands, query) {
  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  if (words.length === 0) {
    return commands;
  }

  const matching = commands.filter(command => words.every(word => command.label.toLowerCase().includes(word)));
  const starts = command => (command.label.toLowerCase().startsWith(words[0]) ? 0 : 1);

  return matching
    .map((command, index) => ({ command, index }))
    .sort((left, right) => starts(left.command) - starts(right.command) || left.index - right.index)
    .map(item => item.command);
}
