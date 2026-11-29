/** A summary of a state as Markdown, to paste into a pull request or a bug report. Pure functions. */

import { attentionItems } from './attention.js';
import { FRAME_BUDGET_MS, describeFrames, frameStats } from './frames.js';
import { describeGc, summarizeGc } from './gc.js';
import { bytes, decimal, ms, number, percent } from './format.js';
import { timingIndex, walk } from './model.js';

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
