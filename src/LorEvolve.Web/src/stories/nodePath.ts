// Import-free apart from types, so `node --test nodePath.test.ts` can run it.
import type { ProjectNodeSummary, ProjectStructureTree } from '../projectEntities/structureTree'

/**
 * Where a story node sits (#599), top first: its scene, its beat, then each node above it, for the drawer's `where`
 * line ("In {scene}, {beat}, {Speech title}"). `nameOf` names an ancestor node in the story's own level words.
 */
export function nodePath(
  tree: ProjectStructureTree,
  node: ProjectNodeSummary,
  scene: string,
  beat: string,
  nameOf: (ancestor: ProjectNodeSummary) => string,
): string[] {
  const byId = new Map(tree.nodes.map((candidate) => [candidate.id, candidate]))
  const above: string[] = []
  const seen = new Set<string>([node.id])
  for (let at = node.parentId; at !== null;) {
    const parent = byId.get(at)
    // A parent missing from the tree, or a loop, ends the path where it is known.
    if (!parent || seen.has(parent.id)) break
    seen.add(parent.id)
    above.unshift(nameOf(parent))
    at = parent.parentId
  }
  return [scene, beat, ...above]
}
