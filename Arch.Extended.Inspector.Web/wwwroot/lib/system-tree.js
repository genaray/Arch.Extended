/**
 * What the dashboard knows about the tree of systems: walking it, finding the timings of a system, and why a system runs when it does.
 * A parallel group starts systems at the same time unless they touch the same data, which is what the systems say about themselves.
 * Pure functions, nothing here touches the page.
 */

/** The phases of a system that are measured, in the order they run. */
export const PHASES = ['BeforeUpdate', 'Update', 'AfterUpdate'];

/**
 * Finds timings by system name and phase.
 *
 * @param {object} state The state of the server.
 * @returns {Map<string, object>} The timings by 'name|phase'.
 */
export function timingIndex(state) {
  const index = new Map();
  for (const timing of state.systems.timings) {
    index.set(`${timing.name}|${timing.phase}`, timing);
  }

  return index;
}

/**
 * Walks a tree of systems, parents before their children.
 *
 * @param {object[]} nodes The systems of a group, or the root groups.
 * @param {number} [depth=0] The depth of these nodes. Only the recursion needs it.
 * @param {object|null} [parent=null] The group these nodes belong to. Only the recursion needs it.
 * @yields {{ node: object, depth: number, parent: object|null }} Every system and group, the parent of a root is null.
 */
export function* walk(nodes, depth = 0, parent = null) {
  for (const node of nodes) {
    yield { node, depth, parent };
    yield* walk(node.children, depth + 1, node);
  }
}

/**
 * What decides when a system runs inside its group.
 * mode is 'sequential' (the group runs one after another), 'alone' (the system does not say what it touches, nothing runs next to it)
 * or 'parallel'. reasons is a list of sentences: the systems it has to wait for and the ones that have to wait for it.
 *
 * @param {object} node The system.
 * @param {object|null} parent The group of the system.
 * @param {object[]} siblings The systems of the group, the node included, in the order they run.
 * @returns {{ mode: 'sequential'|'alone'|'parallel', reasons: string[] }} The explanation.
 */
export function explainSchedule(node, parent, siblings) {
  if (!parent || parent.kind !== 'ParallelGroup') {
    return { mode: 'sequential', reasons: [`${parent?.name ?? 'Its group'} runs its systems one after another, in the order they were added.`] };
  }

  if (node.blocksParallelism) {
    return { mode: 'alone', reasons: ['It does not say what it touches, so it is not known what could run next to it. Override DescribeAccess to say it, then it can run in parallel.'] };
  }

  const position = siblings.indexOf(node);
  const reasons = [];
  siblings.forEach((other, index) => {
    if (other === node || other.kind !== 'System') {
      return;
    }

    const earlier = index < position;
    if (other.blocksParallelism) {
      reasons.push(earlier ? `Waits for ${other.name}, which does not say what it touches.` : `${other.name} waits for it, because that one does not say what it touches.`);
      return;
    }

    const found = overlap(node, other);
    if (found) {
      reasons.push(earlier
        ? `Waits for ${other.name}: ${found.component}, ${found.kind}.`
        : `${other.name} waits for it: ${found.component}, ${found.kind}.`);
    }
  });

  return { mode: 'parallel', reasons: reasons.length > 0 ? reasons : ['Nothing in its group touches the same data, so it can run next to the others.'] };
}

/**
 * How two systems get in each other's way over a component.
 *
 * @param {{ reads: string[], writes: string[] }} node The system that is looked at.
 * @param {{ reads: string[], writes: string[] }} other Another system of the group.
 * @returns {{ component: string, kind: string }|null} The first component they share and how, or null if they do not conflict.
 */
function overlap(node, other) {
  for (const component of node.writes) {
    if (other.writes.includes(component)) {
      return { component, kind: 'both write it' };
    }

    if (other.reads.includes(component)) {
      return { component, kind: 'it writes, the other reads' };
    }
  }

  const readsWrittenByOther = node.reads.find(component => other.writes.includes(component));
  return readsWrittenByOther === undefined ? null : { component: readsWrittenByOther, kind: 'it reads, the other writes' };
}
