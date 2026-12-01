import { useState } from 'react'
import {
  hasNested,
  shownNodes,
  withoutAncestors,
  type TreeType,
  type TypeNode,
  type TypeTree,
} from './typeTree'

/**
 * Which nested types a types list has folded, and the text it is searched for. Both live in the mounted screen only:
 * a new `scopeKey` (another universe, another project) starts with everything open and no text. Type ids are stable,
 * so a refresh, a reorder or a save leaves the folding as it was.
 */
export function useTypeFold(scopeKey: string) {
  const [scope, setScope] = useState(scopeKey)
  const [collapsed, setCollapsed] = useState<ReadonlySet<string>>(new Set())
  const [query, setQuery] = useState('')
  if (scope !== scopeKey) {
    setScope(scopeKey)
    setCollapsed(new Set())
    setQuery('')
  }
  const searching = query.trim() !== ''

  function toggle(id: string) {
    setCollapsed((was) => {
      const next = new Set(was)
      if (!next.delete(id)) next.add(id)
      return next
    })
  }

  /** The rows to draw, folded or searched; a flat list is never filtered, whatever text is left in the box. */
  function shown<T extends TreeType>(tree: TypeTree<T>) {
    return hasNested(tree) ? shownNodes(tree, collapsed, query) : tree.ordered
  }

  /** After a save: open the type it landed in and every type above, so the saved type is not hidden. */
  function reveal(tree: TypeTree<TreeType>, parentId: string | null) {
    setCollapsed((was) => withoutAncestors(tree, was, parentId))
  }

  /**
   * What a row passes to `TypeRow`'s `nested`: a toggle on a type with types under it, a spacer on the others, nothing in
   * a flat list. A list being searched keeps the spacers, not the toggles: the result is not the folded list.
   */
  function nestedOf(tree: TypeTree<TreeType>, node: TypeNode<TreeType>, testId: string) {
    if (!hasNested(tree)) return undefined
    if (searching || node.children.length === 0) return null
    return {
      open: !collapsed.has(node.type.id),
      count: node.children.length,
      name: node.type.name,
      onToggle: () => toggle(node.type.id),
      testId,
    }
  }

  return { collapsed, query, setQuery, searching, toggle, reveal, shown, nestedOf }
}

export type TypeFold = ReturnType<typeof useTypeFold>
