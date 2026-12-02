// The tree's shape and its pure helpers (#290), import-free so `node --test` can run them.

/** A project's rule-shaped structure (#290): acts, sequences, scenes, beats, and the levels later formats add. */
import type { CanonStatusValue, FieldImageRef } from '../lore/types'
import type { ProjectLevel } from './levelRows'

/** The longest text one node may hold: the API's `SeriesLimits.ScriptMaxLength`, which refuses anything longer. */
export const NODE_BODY_MAX_LENGTH = 400_000

/** The levels that may hold a picture (#295). */
export const ART_LEVELS = ['page', 'panel']

export type ProjectNodeSummary = {
  id: string
  parentId: string | null
  level: string
  title: string | null
  summary: string | null
  /** The tree gives only the body's size; one node's body comes from its own route. */
  bodyLength: number
  sortOrder: number
  version: number
  /** The Beat a story node sits under (#616); null for a node of a project or one not under a Beat. */
  beatId?: string | null
  /** Its own Idea / Draft / Canon status (#598), never inherited. */
  canonStatus: CanonStatusValue
  /** A page's or panel's picture (#295); `fieldId` is the node id. */
  image?: FieldImageRef | null
}

/** The tree with the rules that shape it, so the client never holds its own copy of them. */
export type ProjectStructureTree = {
  format: string
  /** The levels in order, each with the author's label or null for the built-in word (#616). */
  levels: ProjectLevel[]
  roots: string[]
  children: Record<string, string[]>
  nodes: ProjectNodeSummary[]
}

/** A node's children in their places; `null` gives the roots. */
export function childrenOf(tree: ProjectStructureTree, parentId: string | null) {
  return tree.nodes
    .filter((node) => node.parentId === parentId)
    .sort((a, b) => a.sortOrder - b.sortOrder)
}

/** The levels that may be added under a node of `level`, or at the root when `level` is null. */
export function addableLevels(tree: ProjectStructureTree, level: string | null) {
  return level === null ? tree.roots : (tree.children[level] ?? [])
}

/** How many nodes sit inside `nodeId`, at any depth: what a delete takes with it. */
export function descendantCount(tree: ProjectStructureTree, nodeId: string): number {
  return childrenOf(tree, nodeId).reduce(
    (count, child) => count + 1 + descendantCount(tree, child.id),
    0,
  )
}

/**
 * Where a node may move to: every other node whose level may hold it and that is not inside it, plus the root
 * (`null`) when its level may be a root. Its current parent is left out.
 */
export function moveTargets(
  tree: ProjectStructureTree,
  node: ProjectNodeSummary,
): (ProjectNodeSummary | null)[] {
  const inside = new Set<string>([node.id])
  const walk = (id: string) =>
    childrenOf(tree, id).forEach((child) => {
      inside.add(child.id)
      walk(child.id)
    })
  walk(node.id)

  const parents: (ProjectNodeSummary | null)[] = tree.nodes.filter(
    (candidate) =>
      !inside.has(candidate.id) &&
      candidate.id !== node.parentId &&
      (tree.children[candidate.level] ?? []).includes(node.level),
  )

  return node.parentId !== null && tree.roots.includes(node.level) ? [null, ...parents] : parents
}

/**
 * Where a story node under a Beat may move (#599): the same rule as `moveTargets`, with the beat as the top (`null`,
 * when a beat may hold its level) and only nodes on the same beat, so a move never takes it to another beat.
 */
export function beatMoveTargets(
  tree: ProjectStructureTree,
  node: ProjectNodeSummary,
  beatId: string,
): (ProjectNodeSummary | null)[] {
  return moveTargets({ ...tree, roots: addableLevels(tree, 'beat') }, node).filter(
    (target) => target === null || target.beatId === beatId,
  )
}
