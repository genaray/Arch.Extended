/** Saving the state of the dashboard to a file, and reading it back, so a moment of a game can be sent along with a bug report. Pure functions. */

/** Tells a snapshot file from any other json. */
export const SNAPSHOT_FORMAT = 'arch-inspector-snapshot';
/** The version of the file format. A file of a higher version is not read, because it may mean something else. */
export const SNAPSHOT_VERSION = 1;

/** The parts of a state without which the views can not be drawn. */
const REQUIRED_PARTS = ['world', 'systems', 'trace', 'history', 'findings', 'frames'];

/**
 * The content of a snapshot file.
 *
 * @param {object} state The state of the server.
 * @param {Date} [savedAt] When it was saved.
 * @returns {object} The object to write as json.
 */
export function createSnapshot(state, savedAt = new Date()) {
  return { format: SNAPSHOT_FORMAT, version: SNAPSHOT_VERSION, savedAt: savedAt.toISOString(), state };
}

/**
 * A name for the file that sorts by time and has no characters a system minds: 'arch-inspector-2026-11-27-153000.json'.
 *
 * @param {Date} savedAt When it was saved.
 * @returns {string} The file name.
 */
export function snapshotFileName(savedAt) {
  const stamp = savedAt.toISOString().slice(0, 19).replace('T', '-').replaceAll(':', '');
  return `arch-inspector-${stamp}.json`;
}

/**
 * Reads the text of a snapshot file.
 *
 * @param {string} text The content of the file.
 * @returns {{ ok: true, state: object, savedAt: Date }|{ ok: false, message: string }} The state, or what is wrong in words for the user.
 */
export function parseSnapshot(text) {
  let content;
  try {
    content = JSON.parse(text);
  } catch {
    return { ok: false, message: 'This is not a snapshot of the Arch Inspector: the file is not JSON.' };
  }

  if (content?.format !== SNAPSHOT_FORMAT) {
    return { ok: false, message: 'This is not a snapshot of the Arch Inspector.' };
  }

  if (content.version > SNAPSHOT_VERSION) {
    return { ok: false, message: 'This snapshot was saved by a newer version of the Arch Inspector. Update the dashboard to open it.' };
  }

  const missing = REQUIRED_PARTS.filter(part => content.state?.[part] === undefined);
  if (missing.length > 0) {
    return { ok: false, message: `The snapshot is incomplete, it lacks ${missing.join(', ')}.` };
  }

  return { ok: true, state: content.state, savedAt: new Date(content.savedAt) };
}
