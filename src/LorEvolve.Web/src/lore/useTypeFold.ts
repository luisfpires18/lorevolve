import { useState } from 'react'
import {
  foldFor,
  hasNested,
  nestedFor,
  shownNodes,
  withoutAncestors,
  type FoldState,
  type TreeType,
  type TypeNode,
  type TypeTree,
} from './typeTree'

/**
 * Which nested types a types list has folded, and the text it is searched for. Both live in the mounted screen only:
 * a new `scopeKey` (another universe, another project) starts with everything open and no text, from its first render.
 * Type ids are stable, so a refresh, a reorder or a save leaves the folding as it was.
 */
export function useTypeFold(scopeKey: string) {
  const [state, setState] = useState<FoldState>({
    scope: scopeKey,
    collapsed: new Set(),
    query: '',
  })
  const { collapsed, query } = foldFor(state, scopeKey)
  const searching = query.trim() !== ''

  function update(change: (was: FoldState) => Partial<FoldState>) {
    setState((was) => {
      const current = foldFor(was, scopeKey)
      return { ...current, ...change(current) }
    })
  }

  function toggle(id: string) {
    update((was) => {
      const next = new Set(was.collapsed)
      if (!next.delete(id)) next.add(id)
      return { collapsed: next }
    })
  }

  /** The rows to draw, folded or searched; a flat list is never filtered, whatever text is left in the box. */
  function shown<T extends TreeType>(tree: TypeTree<T>) {
    return hasNested(tree) ? shownNodes(tree, collapsed, query) : tree.ordered
  }

  /** After a save: open the type it landed in and every type above, so the saved type is not hidden. */
  function reveal(tree: TypeTree<TreeType>, parentId: string | null) {
    update((was) => ({ collapsed: withoutAncestors(tree, was.collapsed, parentId) }))
  }

  /** What a row passes to `TypeRow`'s `nested`; see `nestedFor`. */
  function nestedOf(tree: TypeTree<TreeType>, node: TypeNode<TreeType>, testId: string) {
    const nested = nestedFor(tree, node, { collapsed, searching })
    return nested ? { ...nested, onToggle: () => toggle(node.type.id), testId } : nested
  }

  return {
    collapsed,
    query,
    setQuery: (text: string) => update(() => ({ query: text })),
    searching,
    toggle,
    reveal,
    shown,
    nestedOf,
  }
}

export type TypeFold = ReturnType<typeof useTypeFold>
