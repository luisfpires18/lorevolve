import { useMemo, useState } from 'react'
import {
  addMany,
  drop as dropKeys,
  emptySelection,
  replaceAll,
  toggleItem,
  type SelectionItem,
  type SelectionState,
} from './selectionState'

/**
 * Select mode over a list: whether it is on, and what is selected. What is selected belongs to `scope`, the dataset
 * (search, filters, type), not the page, sort or page size, so it survives paging. Another scope is another list: the
 * selection is dropped, `clearedNotice` is set until the next verb, and it happens while rendering so no frame shows
 * the old selection on the new list. A caller that still passes a page-only scope behaves as before.
 * `pageIds` are the keys Select page takes; `pageItems` carries their label and payload when the caller needs them.
 * Keys are opaque: the caller picks them (an id, or kind plus id). Callers add their own steps around the verbs.
 */
export function useSelection<P = unknown>({
  scope,
  pageIds,
  pageItems,
}: {
  scope: string
  pageIds: string[]
  pageItems?: readonly SelectionItem<P>[]
}) {
  const [isSelecting, setIsSelecting] = useState(false)
  const [selection, setSelection] = useState<{
    scope: string
    items: SelectionState<P>
    cleared: boolean
  }>({ scope, items: emptySelection, cleared: false })

  // Render-phase reset of this component's own state (React's documented pattern): no hook is skipped or reordered.
  if (selection.scope !== scope) {
    setSelection({ scope, items: emptySelection, cleared: selection.items.size > 0 })
  }
  const items = selection.scope === scope ? selection.items : emptySelection
  const selectedIds: ReadonlySet<string> = useMemo(() => new Set(items.keys()), [items])
  const selectedItems = useMemo(() => [...items.values()], [items])

  const set = (next: SelectionState<P>) => setSelection({ scope, items: next, cleared: false })
  const asItem = (key: string): SelectionItem<P> =>
    pageItems?.find((item) => item.key === key) ?? { key, label: key, payload: undefined as P }

  return {
    isSelecting,
    setIsSelecting,
    selectedIds,
    selectedItems,
    count: items.size,
    clearedNotice: selection.scope === scope && selection.cleared,
    toggle: (key: string, item?: SelectionItem<P>) => set(toggleItem(items, item ?? asItem(key))),
    selectPage: () => set(addMany(items, pageItems ?? pageIds.map(asItem))),
    selectAll: (all: readonly SelectionItem<P>[]) => set(replaceAll(all)),
    drop: (keys: Iterable<string>) => set(dropKeys(items, keys)),
    clear: () => set(emptySelection),
    stop: () => {
      set(emptySelection)
      setIsSelecting(false)
    },
  }
}
