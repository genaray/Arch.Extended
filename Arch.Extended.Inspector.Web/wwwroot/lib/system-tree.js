/**
 * What the dashboard knows about the tree of systems: walking it, finding the timings of a system, and why a system runs when it does.
 * A parallel group runs its systems as a graph: a system waits only for the earlier systems it conflicts with, is ordered after, or that run alone.
 * The server plans that, the dashboard words it.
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
 * mode is 'sequential' (the group runs one after another), 'alone' (nothing runs next to the system, it waits for everything before it and everything after waits for it)
 * or 'parallel'. reasons is a list of sentences: the systems it has to wait for and the ones that have to wait for it.
 * What waits for what is planned by the parallel group and arrives as waitsFor, a list of { system, reason } per system, where system is an index into siblings
 * and reason is 'Conflict', 'Order' or 'Barrier'. Only the component of a conflict is looked up here.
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
    return { mode: 'alone', reasons: ['It runs alone because it does not say what it touches, or is exclusive: it waits for everything before it and everything after it waits for it. Override DescribeAccess to say what it touches, then it can run in parallel.'] };
  }

  const reasons = node.waitsFor.map(wait => explainWait(node, siblings[wait.system], wait.reason));
  siblings.forEach(other => {
    const wait = other.waitsFor.find(candidate => siblings[candidate.system] === node);
    if (wait) {
      reasons.push(explainWaiter(node, other, wait.reason));
    }
  });

  return { mode: 'parallel', reasons: reasons.length > 0 ? reasons : ['Nothing in its group has to run before or after it, so it can run next to the others.'] };
}

/**
 * Says why a system waits for an earlier one.
 *
 * @param {object} node The system that waits.
 * @param {object} earlier The system it waits for.
 * @param {string} reason 'Conflict', 'Order' or 'Barrier'.
 * @returns {string} The sentence.
 */
function explainWait(node, earlier, reason) {
  switch (reason) {
    case 'Order':
      return `Waits for ${earlier.name}, it is ordered after it.`;
    case 'Barrier':
      return `Waits for ${earlier.name}, which runs alone.`;
    default:
      return `Waits for ${earlier.name}: ${describeOverlap(node, earlier)}.`;
  }
}

/**
 * Says why a later system waits for this one.
 *
 * @param {object} node The system that is looked at.
 * @param {object} later The system that waits for it.
 * @param {string} reason 'Conflict', 'Order' or 'Barrier'.
 * @returns {string} The sentence.
 */
function explainWaiter(node, later, reason) {
  switch (reason) {
    case 'Order':
      return `${later.name} waits for it, it is ordered after this one.`;
    case 'Barrier':
      return `${later.name} waits for it, because that one runs alone.`;
    default:
      return `${later.name} waits for it: ${describeOverlap(node, later)}.`;
  }
}

/**
 * How two systems that conflict get in each other's way, as a phrase: the first component they share and whether it is read or written.
 *
 * @param {{ reads: string[], writes: string[] }} node The system that is looked at.
 * @param {{ reads: string[], writes: string[] }} other The system it conflicts with, so they share a component.
 * @returns {string} For example 'Position, it reads, the other writes'.
 */
function describeOverlap(node, other) {
  for (const component of node.writes) {
    if (other.writes.includes(component)) {
      return `${component}, both write it`;
    }

    if (other.reads.includes(component)) {
      return `${component}, it writes, the other reads`;
    }
  }

  return `${node.reads.find(component => other.writes.includes(component))}, it reads, the other writes`;
}
