import { useCallback, useState } from 'react'
import { useAsyncRead } from '../lib/useAsyncRead'
import { errorText } from '../lib/errorText'
import { t } from '../i18n'
import { createRecoveryType, restoreWithType, typeRecovery } from './api'
import {
  initialMapping,
  latestOnly,
  previewFor,
  runLatest,
  toRequest,
  type RecoveryAnswer,
  type RecoveryMapping,
} from './trashTypeMapping'
import type { TrashItem, TrashRecoveryRestored, TrashTypeRecoveryPreview } from './types'

export type RecoveryMode = 'move' | 'create'

/**
 * Restoring a trashed entry whose type was deleted (#610): which entry, what it holds, the way back the author chose
 * (Move to existing type or Create another type), the picked type and where each field goes. Nothing is restored until
 * `restore`; closing at any step leaves the entry in the Trash.
 */
export function useTypeRecovery(universeId: string) {
  const [item, setItem] = useState<TrashItem | null>(null)
  // The author's "restore private" answer, taken before the drawer opened.
  const [keepPrivate, setKeepPrivate] = useState(false)
  const [createError, setCreateError] = useState<string | null>(null)
  const [mode, setMode] = useState<RecoveryMode>('move')
  const [typeId, setTypeId] = useState('')
  const [newName, setNewName] = useState('')
  const [creating, setCreating] = useState(false)
  const [mapping, setMapping] = useState<RecoveryMapping>({})
  const [mappedFor, setMappedFor] = useState<TrashTypeRecoveryPreview | null>(null)
  const [creates] = useState(latestOnly)
  // Bumped by every open and every pick: a preview counts only for the read of this round, so going A, B and back to A
  // never reuses the first A answer, and reopening the drawer never reuses the last session's.
  const [round, setRound] = useState(0)

  // One abortable read per entry and pick: a newer pick, closing the drawer or leaving the page aborts it.
  const readPreview = useCallback(
    (signal: AbortSignal) =>
      item
        ? typeRecovery(universeId, item.id, typeId || undefined, signal).then((preview) => ({
            entryId: item.id,
            round,
            preview,
          }))
        : undefined,
    [universeId, item, typeId, round],
  )
  const { load, retry } = useAsyncRead(readPreview, {
    keep: true,
    failed: t('data.trash.recovery.readFailed'),
  })
  // The last answer this entry got stays on screen through a failed or pending read, so the type and mode stay usable.
  const [shown, setShown] = useState<RecoveryAnswer | null>(null)
  if (load.kind === 'ready' && load.value !== shown) setShown(load.value)
  // Restore uses `current` only: the answer to this round's pick, never an older one.
  const { current, preview } = previewFor(shown, item?.id ?? null, round)
  const readError = item && load.kind === 'error' ? load.message : null

  // A new answer starts the mapping from its suggestions.
  if (current !== mappedFor) {
    setMappedFor(current)
    setMapping(current?.target ? initialMapping(current.target.suggested) : {})
  }

  function open(entry: TrashItem, privately = false) {
    creates.cancel()
    setCreating(false)
    setCreateError(null)
    setKeepPrivate(privately)
    setRound((now) => now + 1)
    setItem(entry)
    setMode('move')
    setTypeId('')
    setMapping({})
    setNewName(entry.entityTypeName ?? '')
  }

  function close() {
    creates.cancel()
    setCreating(false)
    setCreateError(null)
    setItem(null)
  }

  function pickType(id: string) {
    // A create still pending must not override this choice when it lands.
    creates.cancel()
    setCreating(false)
    setCreateError(null)
    setTypeId(id)
    setRound((now) => now + 1)
    setMapping({})
  }

  function switchMode(next: RecoveryMode) {
    setMode(next)
    pickType('')
  }

  /** "Create another type": the copy is made now, and the entry stays in the Trash until Restore. */
  async function createType() {
    if (!item || creating) return
    setCreating(true)
    setCreateError(null)
    // Its own gate: the follow-up read bumps `reads`, and a closed drawer or another entry cancels this one whole.
    await runLatest(creates, () => createRecoveryType(universeId, item.id, newName.trim()), {
      ok: (made) => {
        setTypeId(made.id)
        setRound((now) => now + 1)
      },
      fail: (error) => setCreateError(errorText(error, t('data.trash.recovery.createFailed'))),
      done: () => setCreating(false),
    })
  }

  /** Restores into the picked type with the author's mapping. A refusal rejects, so the drawer keeps its message. */
  function restore(): Promise<TrashRecoveryRestored> {
    // Only the preview of the type now chosen: never one an older read left behind.
    if (!item || !current?.target || current.target.entityTypeId !== typeId) {
      return Promise.reject(new Error(t('data.trash.recovery.restoreFailed')))
    }
    return restoreWithType(
      universeId,
      item.id,
      current.target.entityTypeId,
      toRequest(current.sourceFields, mapping),
      keepPrivate,
    )
  }

  return {
    item,
    keepPrivate,
    preview,
    readError,
    retry,
    createError,
    mode,
    switchMode,
    typeId,
    pickType,
    newName,
    setNewName,
    creating,
    createType,
    mapping,
    setMapping,
    open,
    close,
    restore,
  }
}
