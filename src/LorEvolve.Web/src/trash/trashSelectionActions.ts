import { t, useI18n } from '../i18n'
import { ApiError } from '../lib/api'
import { discardDraft } from '../lib/localDrafts'
import { bulkDeleteFromTrash, listTrashKeys, TRASH_SELECTION_CHANGED } from './api'
import {
  eraseInChunks,
  keyOf,
  reconcile,
  toSelected,
  type EraseRun,
  type TrashSelected,
} from './bulkEraseRun'
import type { TrashItem } from './types'
import type { WorkspaceContext } from '../pages/UniverseWorkspace'
import type { useAuth } from '../auth/useAuth'
import type { useTrashState } from './useTrashState'

/** Selecting rows and erasing them together: toggling, the page, Select all, clearing, starting and stopping, and the bulk erase. */
export function trashSelectionActions({
  universe,
  user,
  tn,
  load,
  selected,
  selectionLocked,
  selecting,
  universeNow,
  isSelectingAll,
  setIsSelectingAll,
  setBarNotice,
  setIsSelecting,
  setBulkConfirming,
  bulkBusy,
  setBulkBusy,
  setBulkError,
  setOutcome,
  setBlocked,
  bulkWorking,
  bulkDeleteRef,
  selectPageRef,
}: ReturnType<typeof useTrashState> & {
  universe: WorkspaceContext['universe']
  user: ReturnType<typeof useAuth>['user']
  tn: ReturnType<typeof useI18n>['tn']
  load: (signal?: AbortSignal) => void
  selected: readonly TrashSelected[]
  selectionLocked: boolean
}) {
  function toggle(item: TrashItem) {
    if (selectionLocked) return
    selecting.toggle(keyOf(item))
  }

  function selectPage() {
    selecting.selectPage()
    // Select page has nothing left to do once it has; the next step is the delete.
    requestAnimationFrame(() => bulkDeleteRef.current?.focus())
  }

  function clearSelection() {
    selecting.clear()
    setBarNotice(null)
    requestAnimationFrame(() => selectPageRef.current?.focus())
  }

  function stopSelecting() {
    selecting.stop()
    setBarNotice(null)
    setBulkConfirming(false)
    setBulkError(null)
  }

  function startSelecting() {
    setOutcome(null)
    setBlocked(null)
    setIsSelecting(true)
  }

  function askToBulkErase() {
    if (selected.length === 0) return
    setOutcome(null)
    setBlocked(null)
    setBulkError(null)
    setBulkConfirming(true)
  }

  function cancelBulkErase() {
    if (bulkBusy) return
    setBulkError(null)
    setBulkConfirming(false)
    // The question replaced the bar; the focus goes back to the button that asked, once the bar is back.
    requestAnimationFrame(() => bulkDeleteRef.current?.focus())
  }

  /** Select all: every row of the Trash, on every page. A late answer for another universe is dropped. */
  async function selectAll() {
    if (selectionLocked || isSelectingAll) return
    setIsSelectingAll(true)
    setBarNotice(null)
    const startedIn = universe.id
    try {
      const found = await listTrashKeys(universe.id)
      if (universeNow.current !== startedIn) return
      selecting.selectAll(found.items.map(toSelected))
      requestAnimationFrame(() => bulkDeleteRef.current?.focus())
    } catch {
      if (universeNow.current === startedIn) setBarNotice(t('data.trash.bar.selectAllFailed'))
    } finally {
      setIsSelectingAll(false)
    }
  }

  /** Lets go of the recovery copies of exactly what the server erased: each entry's article, each scene's manuscript. */
  function discardCopies({ erasedEntryIds, erasedSceneIds }: EraseRun['erased']) {
    if (!user) return
    const scopes = [
      ...erasedEntryIds.map((contentId) => ({ kind: 'article' as const, contentId })),
      ...erasedSceneIds.map((contentId) => ({ kind: 'manuscript' as const, contentId })),
    ]
    for (const scope of scopes) {
      void discardDraft({ accountId: user.id, universeId: universe.id, ...scope }).catch(
        () => undefined,
      )
    }
  }

  /**
   * Erases every selected row, on any page, in chunks of 100; each chunk is every row or none. A failure before anything
   * went keeps the question and the selection for another try. A run that stops part way (a Trash that changed underneath,
   * 409, or a failure after some chunks went) lets go of what was erased, rereads the Trash to let go of rows no longer in
   * it, keeps the rest selected, and says how many of each.
   */
  async function bulkErase() {
    const rows = selected
    if (bulkWorking.current || rows.length === 0) return
    bulkWorking.current = true
    setBulkBusy(true)
    setBulkError(null)

    try {
      const run = await eraseInChunks(rows, (items) => bulkDeleteFromTrash(universe.id, items))
      discardCopies(run.erased)
      const changed = run.error instanceof ApiError && run.error.code === TRASH_SELECTION_CHANGED

      if (!run.error) {
        stopSelecting()
        setOutcome({
          text: tn('data.trash.outcome.bulkDeleted', run.erased.deleted, { n: run.erased.deleted }),
          link: null,
        })
        load()
        return
      }
      if (!changed && run.done.length === 0) {
        setBulkError(t('data.trash.outcome.bulkFailed'))
        return
      }

      const stopped = [...run.failed, ...run.unprocessed]
      let gone: typeof stopped = []
      if (changed) {
        // Best effort: if the reread fails too, the rows stay selected and the next try says what changed.
        gone = await listTrashKeys(universe.id).then(
          (trash) => reconcile(stopped, trash.items).gone,
          () => [],
        )
      }
      const left = stopped.length - gone.length
      selecting.drop([...run.done, ...gone].map((row) => row.key))
      setBulkConfirming(false)
      if (left === 0) stopSelecting()
      // The focus goes to the message (OutcomeNotice), which says what went and what is still selected.
      setOutcome({
        text: [
          t(changed ? 'data.trash.outcome.bulkChanged' : 'data.trash.outcome.bulkStopped'),
          t('data.trash.outcome.bulkCounts', {
            erased: run.erased.deleted,
            gone: gone.length,
            left,
          }),
        ].join(' '),
        link: null,
      })
      load()
    } finally {
      bulkWorking.current = false
      setBulkBusy(false)
    }
  }

  return {
    toggle,
    selectPage,
    clearSelection,
    stopSelecting,
    startSelecting,
    selectAll,
    askToBulkErase,
    cancelBulkErase,
    bulkErase,
  }
}
