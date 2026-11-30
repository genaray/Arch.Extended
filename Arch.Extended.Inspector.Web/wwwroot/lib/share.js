/**
 * Taking a moment of the game out of the dashboard, which is what the Share menu offers: a snapshot file that the dashboard can open again,
 * and a Markdown report to paste into a pull request or a bug report. Pure functions, nothing here touches the page.
 */

import { bytes, decimal, ms, number, percent } from './format.js';
import { FRAME_BUDGET_MS, attentionItems, describeFrames, describeGc, frameStats, summarizeGc } from './health.js';
import { timingIndex, walk } from './system-tree.js';

// ---- Snapshot ---------------------------------------------------------------------------------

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

// ---- Report -----------------------------------------------------------------------------------

const SLOWEST_SYSTEMS = 8;
const ATTENTION_ITEMS = 10;

/**
 * The report of a state: the figures, what needs attention and the slowest systems.
 *
 * @param {object} state The state of the server.
 * @returns {string} The Markdown.
 */
export function buildReport(state) {
  const { world, history } = state;
  const last = values => values.at(-1) ?? 0;
  const lines = [
    '# Arch Inspector report',
    '',
    `${state.capturedAt.replace('T', ' ').replace(/\.\d+Z$/, ' UTC')} · world ${world.id} · ${number(world.entities)} entities in ${number(world.archetypes)} archetypes (${bytes(world.allocatedBytes)})`,
    '',
    '## Figures',
    '',
    `- System time: ${ms(last(history.systemMs))} per update, ${percent(last(history.systemMs) / FRAME_BUDGET_MS)} of a 60 fps frame`,
    `- Structural changes: ${number(world.changesPerSecond)} per second`,
    `- Frames: ${describeFrames(frameStats(state.frames.intervalMs))}`,
    `- Garbage collector: ${describeGc(summarizeGc(history))}`,
    ''
  ];

  return [...lines, ...attentionSection(state), ...systemsSection(state), ''].join('\n');
}

/**
 * The lines of the section that lists what needs attention.
 *
 * @param {object} state The state of the server.
 * @returns {string[]} The lines.
 */
function attentionSection(state) {
  const items = attentionItems(state, ATTENTION_ITEMS);
  if (items.length === 0) {
    return ['## Needs attention', '', 'Nothing. The advisors found nothing and no system had slow runs.', ''];
  }

  return ['## Needs attention', '', ...items.map(item => `- ${item.kind === 'spikes' ? `**${item.title}** ` : ''}${item.text}`), ''];
}

/**
 * The lines of the table of the slowest systems.
 *
 * @param {object} state The state of the server.
 * @returns {string[]} The lines, none if no system ran.
 */
function systemsSection(state) {
  const timings = timingIndex(state);
  const rows = [...walk(state.systems.roots)]
    .filter(({ node }) => node.kind === 'System')
    .map(({ node }) => ({ name: node.name, timing: timings.get(`${node.name}|Update`) }))
    .filter(row => row.timing?.count > 0)
    .sort((left, right) => right.timing.meanMs - left.timing.meanMs)
    .slice(0, SLOWEST_SYSTEMS);

  if (rows.length === 0) {
    return [];
  }

  return [
    '## Slowest systems',
    '',
    '| System | Mean | p95 | Allocates | Changes per update |',
    '|---|---:|---:|---:|---:|',
    ...rows.map(({ name, timing }) => `| ${name} | ${ms(timing.meanMs)} | ${ms(timing.p95Ms)} | ${timing.allocation ? bytes(timing.allocation.meanBytes) : '-'} | ${timing.changes ? decimal(timing.changes.meanPerRun, 1) : '-'} |`)
  ];
}
