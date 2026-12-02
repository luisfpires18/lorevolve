import { t, useI18n } from '../i18n'
import { useUniverseAccess } from '../universes/access'
import { useRef } from 'react'
import { useOutletContext } from 'react-router-dom'
import { useConfirmFocus } from '../lib/useConfirmFocus'
import { useAuth } from '../auth/useAuth'
import { EmptyState } from '../components/EmptyState'
import type { WorkspaceContext } from './UniverseWorkspace'
import { EraseConfirm } from '../components/trash/EraseConfirm'
import { TrashHeader } from '../components/trash/TrashHeader'
import { TrashNotices } from '../components/trash/TrashNotices'
import { PagedList } from '../components/Pager'
import { TrashRow } from '../components/trash/TrashRow'
import { TrashSelectBar } from '../components/trash/TrashSelectBar'
import { RestoreTypeDrawer } from '../components/trash/RestoreTypeDrawer'
import { trashActions } from '../trash/trashActions'
import { trashSelectionActions } from '../trash/trashSelectionActions'
import { keyOf } from '../trash/trashText'
import { useTrashReads } from '../trash/useTrashReads'
import { useTrashState } from '../trash/useTrashState'
import { useTypeRecovery } from '../trash/useTypeRecovery'

/**
 * What this universe has thrown away, and the one thing to do about each of it.
 *
 * A list, not a dashboard. Nothing is counted, charted or summarised here: the question the screen answers is "what did I
 * lose, and can I have it back". Each row says what it is in words - an entry, a story, a chapter, a scene, an arc, a beat
 * - and where it was, and every other fact about it is readable in its own place the moment it returns.
 *
 * A row whose story or arc is in the Trash too says so and waits: it is never put somewhere else instead.
 *
 * Every row can also be deleted permanently (ADR 0015, 0029 and 0033, amended): a quiet second action that asks first, in
 * the row, naming what goes with it. Never the loud one - Restore is. A row that must wait to be restored can still be
 * deleted.
 */
export default function UniverseTrash() {
  const { tn } = useI18n()
  const access = useUniverseAccess()
  const { universe, refreshProjects } = useOutletContext<WorkspaceContext>()
  const { user } = useAuth()

  const trash = useTrashState(universe.id)
  const {
    setPage,
    state,
    selecting,
    restoring,
    confirming,
    erasing,
    isSelecting,
    bulkConfirming,
    bulkBusy,
    bulkError,
    bulkPanelRef,
  } = trash
  const { load } = useTrashReads({ ...trash, universe })
  const recovery = useTypeRecovery(universe.id)
  // Cancelling a recovery hands the focus back to the Restore button that asked, once the drawer has gone.
  const recoveryPanel = useRef<HTMLElement | null>(null)
  useConfirmFocus(recovery.item, recoveryPanel, () => {
    const id = trash.returnFocusTo.current
    trash.returnFocusTo.current = null
    return id ? trash.restoreButtons.current.get(id) : null
  })
  const rowActions = trashActions({
    ...trash,
    access,
    universe,
    refreshProjects,
    user,
    load,
    recover: recovery.open,
  })

  const result = state.kind === 'ready' ? state.value : null
  const pageItems = result?.items ?? []

  // Every selected row counts, on any page.
  const selectedKeys = selecting.selectedIds
  const selected = selecting.selectedItems
  // While the question is open or the delete is working, the selection cannot change underneath it.
  const selectionLocked = bulkConfirming || bulkBusy

  const selectionActions = trashSelectionActions({
    ...trash,
    universe,
    user,
    tn,
    load,
    selected,
    selectionLocked,
  })
  const { bulkErase, cancelBulkErase } = selectionActions

  const busy =
    restoring !== null || confirming !== null || erasing !== null || recovery.item !== null

  return (
    <article className="trash">
      <TrashHeader
        {...trash}
        {...selectionActions}
        access={access}
        universe={universe}
        pageItems={pageItems}
        busy={busy}
      />

      <TrashNotices {...trash} universe={universe} load={load} />

      {result ? (
        <PagedList
          result={result}
          renderItem={(item) => (
            <TrashRow
              key={keyOf(item)}
              {...trash}
              {...rowActions}
              item={item}
              universe={universe}
              access={access}
              busy={busy}
              selectedKeys={selectedKeys}
              selectionLocked={selectionLocked}
              toggle={selectionActions.toggle}
            />
          )}
          listClassName="trash__list"
          listTestId="trash-list"
          empty={
            <EmptyState
              testId="trash-empty"
              title={t('data.trash.empty.title')}
              hint={t('data.trash.empty.hint')}
            />
          }
          onPage={setPage}
          disabled={selectionLocked}
        />
      ) : null}

      {recovery.item ? (
        <RestoreTypeDrawer
          recovery={recovery}
          onRestored={(restored) => {
            if (recovery.item) rowActions.recovered(recovery.item, restored, recovery.keepPrivate)
            recovery.close()
          }}
          onCancel={() => {
            if (recovery.item) rowActions.recoveryCancelled(recovery.item)
            recovery.close()
          }}
        />
      ) : null}

      {isSelecting && bulkConfirming ? (
        <EraseConfirm
          items={selected.map((row) => row.payload)}
          panelRef={bulkPanelRef}
          busy={bulkBusy}
          error={bulkError}
          onErase={() => void bulkErase()}
          onCancel={cancelBulkErase}
        />
      ) : null}

      {isSelecting && !bulkConfirming ? (
        <TrashSelectBar
          {...trash}
          {...selectionActions}
          selectedCount={selected.length}
          totalCount={result?.totalCount}
          pageItems={pageItems}
        />
      ) : null}
    </article>
  )
}
