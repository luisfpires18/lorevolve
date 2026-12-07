import { childrenOf, type ProjectNodeSummary, type ProjectStructureTree } from './structureTree.ts'

export type ScriptGroup = {
  key: string
  label?: string
  parts: { node: ProjectNodeSummary; title: string }[]
}

/**
 * Depth first: every level holds text, so every node is a part. A top node with parts under it heads its own group;
 * top nodes with none (a short film's scenes) share one unnamed group, so no part is listed twice.
 */
export function scriptGroups(
  tree: ProjectStructureTree,
  title: (node: ProjectNodeSummary) => string,
): ScriptGroup[] {
  const groups: ScriptGroup[] = []
  for (const root of childrenOf(tree, null)) {
    const parts: ScriptGroup['parts'] = []
    const walk = (node: ProjectNodeSummary) => {
      parts.push({ node, title: title(node) })
      childrenOf(tree, node.id).forEach(walk)
    }
    walk(root)
    const last = groups.at(-1)
    if (parts.length > 1) groups.push({ key: root.id, label: title(root), parts })
    else if (last && !last.label)
      groups[groups.length - 1] = { ...last, parts: [...last.parts, ...parts] }
    else groups.push({ key: root.id, parts })
  }
  return groups
}
