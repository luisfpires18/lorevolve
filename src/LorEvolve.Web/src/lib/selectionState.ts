/**
 * The selection as a value: items keyed by an opaque key the caller supplies (a Lore id, or kind plus id in the
 * Trash), so two kinds that share an id stay two items. Every verb returns a new state; none mutates.
 */
export type SelectionItem<P = unknown> = { key: string; label: string; payload: P }
export type SelectionState<P = unknown> = ReadonlyMap<string, SelectionItem<P>>

export const emptySelection: SelectionState<never> = new Map()

export function toggleItem<P>(state: SelectionState<P>, item: SelectionItem<P>): SelectionState<P> {
  const next = new Map(state)
  if (!next.delete(item.key)) next.set(item.key, item)
  return next
}

/** Select page: adds the items, keeps what is already selected (on other pages too). */
export function addMany<P>(
  state: SelectionState<P>,
  items: readonly SelectionItem<P>[],
): SelectionState<P> {
  const next = new Map(state)
  for (const item of items) next.set(item.key, item)
  return next
}

/** Select all: the whole dataset replaces the selection. */
export function replaceAll<P>(items: readonly SelectionItem<P>[]): SelectionState<P> {
  return new Map(items.map((item) => [item.key, item]))
}

/** Takes the keys out, for the rows that were processed. */
export function drop<P>(state: SelectionState<P>, keys: Iterable<string>): SelectionState<P> {
  const next = new Map(state)
  for (const key of keys) next.delete(key)
  return next
}
