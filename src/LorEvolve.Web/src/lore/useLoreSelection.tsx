import { useRef, useState } from 'react'
import { useI18n } from '../i18n'
import { ApiError } from '../lib/api'
import { confirmAction } from '../lib/confirm'
import type { SelectionItem } from '../lib/selectionState'
import { useSelection } from '../lib/useSelection'
import { encodeFieldFilter } from './fieldFilters'
import { useEntrySource } from './entrySource'
import { trashInChunks, type TrashRun } from './trashSelectedRun'
import type { EntityPage, EntityQuery } from './types'

/**
 * Selecting entries of the list, across pages, and moving them to the Trash together. What is selected belongs to the
 * dataset (source, type, group, status, search, filters), not to the page, size or sort: paging and sorting keep it,
 * and another dataset clears it with a notice. Select all names every matching entry through the source.
 */
export function useLoreSelection({
  query,
  result,
  reread,
}: {
  /** The dataset the list shows; its page is not part of it. */
  query: EntityQuery
  result: EntityPage | null
  reread: () => void
}) {
  const { t, tn } = useI18n()
  const entrySource = useEntrySource()
  const pageItems = result?.items ?? []
  const scope = [
    entrySource.href.list(),
    query.entityTypeId,
    query.entityTypeGroupId,
    query.canonStatus,
    query.search,
    query.exact,
    (query.fieldFilters ?? []).map(encodeFieldFilter).join('&'),
  ].join('|')
  const scopeNow = useRef(scope)
  scopeNow.current = scope

  const selection = useSelection<undefined>({
    scope,
    pageIds: pageItems.map((item) => item.id),
    pageItems: pageItems.map((item) => ({ key: item.id, label: item.name, payload: undefined })),
  })
  const { selectedItems, drop, stop: stopSelecting } = selection
  const [isTrashing, setIsTrashing] = useState(false)
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null)
  const [isSelectingAll, setIsSelectingAll] = useState(false)
  const busy = useRef(false)
  // Said on the dataset it happened in: a trash result, or the line a problem leaves on the bar.
  const [trashed, setTrashed] = useState<{ text: string; scope: string } | null>(null)
  const [problem, setProblem] = useState<{ text: string; scope: string } | null>(null)

  const reason = (error: unknown) =>
    error instanceof ApiError ? error.message : t('lore.page.trash.tryAgain')

  /** Select all: every entry the list matches, on every page, that the caller may move to the Trash. */
  async function selectAll() {
    if (busy.current) return
    busy.current = true
    setIsSelectingAll(true)
    setProblem(null)
    const startedIn = scope
    try {
      const found = await entrySource.listIds(query)
      // The list changed while the ids were coming: they belong to a list that is no longer shown.
      if (scopeNow.current !== startedIn) return
      selection.selectAll(
        found.items.map((item) => ({ key: item.id, label: item.name, payload: undefined })),
      )
    } catch (error) {
      if (scopeNow.current === startedIn) {
        setProblem({ text: t('lore.page.selectAllFailed', { reason: reason(error) }), scope })
      }
    } finally {
      busy.current = false
      setIsSelectingAll(false)
    }
  }

  /**
   * Moves what is selected to the Trash after one question that says what it means: out of Lore, not erased,
   * restorable. It goes a chunk at a time; a chunk is all or nothing. A refused chunk stops the run: what moved and what
   * was already gone leave the selection, everything else stays selected and the bar says how it went.
   */
  async function trashSelected() {
    const items = selectedItems
    const count = items.length
    if (busy.current || count === 0) return

    busy.current = true
    setProblem(null)
    const outcome: { run?: TrashRun } = {}
    try {
      const moved = await confirmAction({
        title: tn('lore.page.trash.title', count, { n: count }),
        message: tn('lore.page.trash.message', count),
        details:
          count <= 5 ? items.map((item) => <bdi key={item.key}>{item.label}</bdi>) : undefined,
        confirmLabel: t('lore.page.trash.confirm', { n: count }),
        busyLabel: t('lore.page.trash.busy'),
        variant: 'warning',
        failure: (error) => t('lore.page.trash.failure', { reason: reason(error) }),
        action: async () => {
          setIsTrashing(true)
          try {
            const run = await trashInChunks(
              items,
              (ids) => entrySource.removeMany(ids),
              (done, total) => setProgress({ done, total }),
            )
            outcome.run = run
            // Nothing moved and nothing was gone: the dialog stays open with the reason, to try again.
            if (run.done.length === 0 && run.gone.length === 0 && run.error) throw run.error
          } finally {
            setIsTrashing(false)
            setProgress(null)
          }
        },
      })
      const run = outcome.run
      if (!moved || !run) return

      const left = run.failed.length - run.gone.length + run.unprocessed.length
      const goneText =
        run.gone.length > 0
          ? tn('lore.page.trash.gone', run.gone.length, { n: run.gone.length })
          : ''
      drop([...run.done, ...run.gone].map((item) => item.key))
      if (left === 0) {
        const movedText =
          run.done.length > 0
            ? tn('lore.page.trash.moved', run.done.length, { n: run.done.length })
            : ''
        setTrashed({ text: [movedText, goneText].filter(Boolean).join(' '), scope })
        stopSelecting()
      } else {
        const partial = tn('lore.page.trash.partial', left, {
          moved: run.done.length,
          total: count,
          n: left,
          reason: reason(run.error),
        })
        setProblem({ text: [partial, goneText].filter(Boolean).join(' '), scope })
      }
      reread()
    } finally {
      busy.current = false
    }
  }

  const trashedNotice = trashed?.scope === scope ? trashed.text : null

  return {
    isSelecting: selection.isSelecting,
    setIsSelecting: selection.setIsSelecting,
    isTrashing,
    progress,
    isSelectingAll,
    selectedIds: selection.selectedIds,
    pageItems,
    selected: selectedItems as readonly SelectionItem<undefined>[],
    totalCount: result?.totalCount,
    clearedNotice: selection.clearedNotice,
    problem: problem?.scope === scope ? problem.text : null,
    toggle: selection.toggle,
    selectPage: selection.selectPage,
    selectAll,
    clearSelection: () => {
      setProblem(null)
      selection.clear()
    },
    stopSelecting: () => {
      setProblem(null)
      stopSelecting()
    },
    trashSelected,
    trashedNotice,
  }
}
