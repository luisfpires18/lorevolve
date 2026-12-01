import type { EntityType } from './typeDefinitions'

/**
 * The one reading of a universe's type forest on the client (ADR 0007 amendment, 2026-10-01): built from ids, never from the
 * order a list arrived in, and walked with a visited set so a malformed graph ends the walk instead of looping. Every screen
 * that lists types for a choice - Lore, the Types screen, New entry, Mass create - orders them through `ordered`.
 */
/** What the tree reads of a type: a lore type and a project's own type (#144) both have it. */
export interface TreeType {
  id: string
  name: string
  parentId: string | null
  displayOrder: number
}

export interface TypeNode<T extends TreeType = EntityType> {
  type: T
  depth: number
  /** Root first, the type itself last. */
  path: T[]
  children: TypeNode<T>[]
}

export interface TypeTree<T extends TreeType = EntityType> {
  roots: TypeNode<T>[]
  /** Every type, a parent before its descendants, siblings by their place, then name. */
  ordered: TypeNode<T>[]
  byId: Map<string, TypeNode<T>>
}

function bySiblingOrder(a: TreeType, b: TreeType) {
  return (
    a.displayOrder - b.displayOrder ||
    (a.name < b.name ? -1 : a.name > b.name ? 1 : 0) ||
    (a.id < b.id ? -1 : 1)
  )
}

export function buildTypeTree<T extends TreeType>(types: readonly T[]): TypeTree<T> {
  const ids = new Set(types.map((type) => type.id))
  const childrenOf = new Map<string | null, T[]>()
  for (const type of types) {
    const parent = type.parentId !== null && ids.has(type.parentId) ? type.parentId : null
    childrenOf.set(parent, [...(childrenOf.get(parent) ?? []), type])
  }
  for (const list of childrenOf.values()) list.sort(bySiblingOrder)

  const byId = new Map<string, TypeNode<T>>()
  const ordered: TypeNode<T>[] = []

  function visit(type: T, parent: TypeNode<T> | null): TypeNode<T> | null {
    if (byId.has(type.id)) return null
    const node: TypeNode<T> = {
      type,
      depth: parent ? parent.depth + 1 : 0,
      path: [...(parent?.path ?? []), type],
      children: [],
    }
    byId.set(type.id, node)
    ordered.push(node)
    for (const child of childrenOf.get(type.id) ?? []) {
      const below = visit(child, node)
      if (below) node.children.push(below)
    }
    return node
  }

  const roots: TypeNode<T>[] = []
  for (const root of childrenOf.get(null) ?? []) {
    const node = visit(root, null)
    if (node) roots.push(node)
  }
  // Anything no root reaches - only a malformed graph - is listed as a root rather than lost.
  for (const type of [...types].sort(bySiblingOrder)) {
    const node = visit(type, null)
    if (node) roots.push(node)
  }

  return { roots, ordered, byId }
}

/** The type's ancestors and itself, as one readable label: "Runes › Material Runes › Metal Runes". */
export function typePathLabel(node: TypeNode<TreeType>) {
  return node.path.map((type) => type.name).join(' › ')
}

/** The type and every type beneath it, at any depth. */
export function branchIds(node: TypeNode<TreeType>): Set<string> {
  const ids = new Set<string>()
  const pending = [node]
  while (pending.length > 0) {
    const current: TypeNode<TreeType> = pending.pop()!
    if (ids.has(current.type.id)) continue
    ids.add(current.type.id)
    pending.push(...current.children)
  }
  return ids
}

/**
 * Every type for a `<select>` that picks exactly one: in the hierarchy's order, each labelled with its whole path - the
 * words say where it sits, not indentation a select cannot show.
 */
export function typeChoices(types: readonly EntityType[]) {
  return buildTypeTree(types).ordered.map((node) => ({
    type: node.type,
    label: typePathLabel(node),
  }))
}

/** Whether any type in the list has a type nested under it: a flat list has nothing to fold. */
export function hasNested(tree: TypeTree<TreeType>) {
  return tree.ordered.some((node) => node.children.length > 0)
}

/**
 * The rows a foldable list draws, in `ordered`'s order. Folding hides a type's whole branch. Searching ignores the folding
 * (it never changes it): every type whose name holds the text, with each type above it so the path reads.
 */
export function shownNodes<T extends TreeType>(
  tree: TypeTree<T>,
  collapsed: ReadonlySet<string>,
  query = '',
): TypeNode<T>[] {
  const text = query.trim().toLocaleLowerCase()
  if (!text) {
    return tree.ordered.filter((node) => !node.path.slice(0, -1).some((o) => collapsed.has(o.id)))
  }
  const keep = new Set<string>()
  for (const node of tree.ordered) {
    if (!node.type.name.toLocaleLowerCase().includes(text)) continue
    for (const above of node.path) keep.add(above.id)
  }
  return tree.ordered.filter((node) => keep.has(node.type.id))
}

/** The folded set without that type and every type above it: what shows a type just saved inside a folded branch. */
export function withoutAncestors(
  tree: TypeTree<TreeType>,
  collapsed: ReadonlySet<string>,
  parentId: string | null,
): ReadonlySet<string> {
  const node = parentId === null ? undefined : tree.byId.get(parentId)
  if (!node || !node.path.some((type) => collapsed.has(type.id))) return collapsed
  const next = new Set(collapsed)
  for (const type of node.path) next.delete(type.id)
  return next
}

/** What a fold remembers for one scope (a universe, a project). */
export interface FoldState {
  scope: string
  collapsed: ReadonlySet<string>
  query: string
}

/** The fold as `scopeKey` sees it: another scope's folding and text are never read, not even for one render. */
export function foldFor(state: FoldState, scopeKey: string): FoldState {
  return state.scope === scopeKey ? state : { scope: scopeKey, collapsed: new Set(), query: '' }
}

/**
 * A row's `nested`: a toggle on a type with types under it, a spacer on the others, nothing in a flat list. A list being
 * searched is a result list: no toggles and no spacers.
 */
export function nestedFor(
  tree: TypeTree<TreeType>,
  node: TypeNode<TreeType>,
  { collapsed, searching }: { collapsed: ReadonlySet<string>; searching: boolean },
) {
  if (searching || !hasNested(tree)) return undefined
  if (node.children.length === 0) return null
  return { open: !collapsed.has(node.type.id), count: node.children.length, name: node.type.name }
}
