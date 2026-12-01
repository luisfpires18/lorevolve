import { useRef, useState } from 'react'
import { useOutletContext } from 'react-router-dom'
import { useAuth } from '../auth/useAuth'
import { useI18n } from '../i18n'
import { ApiError } from '../lib/api'
import { confirmAction } from '../lib/confirm'
import { discardDraft } from '../lib/localDrafts'
import type { SelectionItem } from '../lib/selectionState'
import { useSelection } from '../lib/useSelection'
import type { WorkspaceContext } from '../pages/UniverseWorkspace'
import { bulkDeleteFromTrash } from '../trash/api'
import { TrashKind } from '../trash/types'
import { useUniverseAccess } from '../universes/access'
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
  const universeId = useOutletContext<WorkspaceContext | undefined>()?.universe.id
  const { user } = useAuth()
  const canErase = useUniverseAccess().permanentlyDelete && !!universeId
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
  const [isErasing, setIsErasing] = useState(false)
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null)
  const [isSelectingAll, setIsSelectingAll] = useState(false)
  const busy = useRef(false)
  // Said on the dataset it happened in: a trash result, or the line a problem leaves on the bar.
  const [trashed, setTrashed] = useState<{ text: string; scope: string } | null>(null)
  // Erase: rows moved to the Trash but not erased stay selected; the next erase only erases them, never moves them again.
  const stranded = useRef({ scope, keys: new Set<string>() })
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
      found.items.forEach((item) => stranded.current.keys.delete(item.id))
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
   * Moves what is selected to the Trash, or with `erase` deletes it for good, after one question that says what it means.
   * Moving: out of Lore, not erased, restorable. Erasing (owner only): each chunk is moved, then erased. It goes a chunk
   * at a time; a chunk is all or nothing. A refused chunk stops the run: what went and what was already gone leave the
   * selection, everything else stays selected and the bar says how it went.
   */
  async function run(erase: boolean) {
    const items = selectedItems
    const count = items.length
    if (busy.current || count === 0 || (erase && !universeId)) return

    busy.current = true
    setProblem(null)
    const outcome: { run?: TrashRun } = {}
    const named = items.filter((item) => item.label)
    const shown = named.slice(0, 5)
    try {
      const moved = await confirmAction({
        title: tn(erase ? 'lore.page.erase.title' : 'lore.page.trash.title', count, { n: count }),
        message: tn(erase ? 'lore.page.erase.message' : 'lore.page.trash.message', count),
        details: erase
          ? [
              ...shown.map((item) => <bdi key={item.key}>{item.label}</bdi>),
              ...(shown.length > 0 && count > shown.length
                ? [t('lore.page.erase.more', { n: count - shown.length })]
                : []),
            ]
          : count <= 5
            ? items.map((item) => <bdi key={item.key}>{item.label}</bdi>)
            : undefined,
        confirmLabel: t(erase ? 'lore.page.erase.confirm' : 'lore.page.trash.confirm', {
          n: count,
        }),
        busyLabel: t(erase ? 'shell.confirm.permanent.busy' : 'lore.page.trash.busy'),
        variant: erase ? 'destructive' : 'warning',
        failure: (error) =>
          t(erase ? 'lore.page.erase.failure' : 'lore.page.trash.failure', {
            reason: reason(error),
          }),
        action: async () => {
          setIsTrashing(true)
          setIsErasing(erase)
          try {
            const result = await trashInChunks(
              items,
              (ids) => entrySource.removeMany(ids),
              (done, total) => setProgress({ done, total }),
              erase && universeId
                ? async (ids) => {
                    await bulkDeleteFromTrash(
                      universeId,
                      ids.map((id) => ({ kind: TrashKind.Entry, id })),
                    )
                  }
                : undefined,
              stranded.current.scope === scope ? stranded.current.keys : undefined,
            )
            outcome.run = result
            // Nothing went and nothing was gone: the dialog stays open with the reason, to try again.
            const changed = result.gone.length > 0 || result.inTrash.length > 0
            if (result.done.length === 0 && !changed && result.error) throw result.error
          } finally {
            setIsTrashing(false)
            setIsErasing(false)
            setProgress(null)
          }
        },
      })
      const result = outcome.run
      if (!moved || !result) return

      const gone = result.gone.length
      const inTrash = result.inTrash.length
      const left = result.failed.length - gone + result.unprocessed.length
      const goneText = gone > 0 ? tn('lore.page.trash.gone', gone, { n: gone }) : ''
      const inTrashText = inTrash > 0 ? tn('lore.page.erase.inTrash', inTrash, { n: inTrash }) : ''
      drop([...result.done, ...result.gone].map((item) => item.key))
      if (erase) {
        const keys = stranded.current.scope === scope ? stranded.current.keys : new Set<string>()
        for (const item of result.done) keys.delete(item.key)
        for (const item of result.inTrash) keys.add(item.key)
        stranded.current = { scope, keys }
      }
      if (erase && user && universeId) {
        // The recovery copies of what was erased are no use any more.
        for (const item of result.done) {
          void discardDraft({
            accountId: user.id,
            universeId,
            kind: 'article',
            contentId: item.key,
          }).catch(() => undefined)
        }
      }
      const reasonText = reason(result.error)
      if (left === 0) {
        const done = result.done.length
        const movedText =
          done === 0
            ? ''
            : erase
              ? tn('lore.page.erase.done', done, { n: done })
              : tn('lore.page.trash.moved', done, { n: done })
        setTrashed({ text: [movedText, goneText].filter(Boolean).join(' '), scope })
        stopSelecting()
      } else {
        const partial = erase
          ? [
              t('lore.page.erase.deletedOf', { done: result.done.length, total: count }),
              tn('lore.page.erase.stillSelected', left, { n: left }),
              reasonText,
              inTrashText,
            ]
              .filter(Boolean)
              .join(' ')
          : tn('lore.page.trash.partial', left, {
              moved: result.done.length,
              total: count,
              n: left,
              reason: reasonText,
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
    isErasing,
    canErase,
    progress,
    isSelectingAll,
    selectedIds: selection.selectedIds,
    pageItems,
    selected: selectedItems as readonly SelectionItem<undefined>[],
    totalCount: result?.totalCount,
    clearedNotice: selection.clearedNotice,
    problem: problem?.scope === scope ? problem.text : null,
    // A row picked from the list is live in Lore (it may have been restored from the Trash since), so it is moved first again.
    toggle: (key: string, item?: SelectionItem<undefined>) => {
      stranded.current.keys.delete(key)
      selection.toggle(key, item)
    },
    selectPage: () => {
      pageItems.forEach((item) => stranded.current.keys.delete(item.id))
      selection.selectPage()
    },
    selectAll,
    clearSelection: () => {
      stranded.current.keys.clear()
      setProblem(null)
      selection.clear()
    },
    stopSelecting: () => {
      stranded.current.keys.clear()
      setProblem(null)
      stopSelecting()
    },
    trashSelected: () => run(false),
    eraseSelected: () => run(true),
    trashedNotice,
  }
}
