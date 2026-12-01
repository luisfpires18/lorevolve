import { useCallback, useState } from 'react'
import { useAsyncRead } from '../lib/useAsyncRead'
import { errorText } from '../lib/errorText'
import { t } from '../i18n'
import { createRecoveryType, restoreWithType, typeRecovery } from './api'
import {
  initialMapping,
  latestOnly,
  runLatest,
  toRequest,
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

  // One abortable read per entry and picked type: a newer pick, closing the drawer or leaving the page aborts it.
  const readPreview = useCallback(
    (signal: AbortSignal) =>
      item
        ? typeRecovery(universeId, item.id, typeId || undefined, signal).then((preview) => ({
            entryId: item.id,
            typeId,
            preview,
          }))
        : undefined,
    [universeId, item, typeId],
  )
  const { load } = useAsyncRead(readPreview, {
    keep: true,
    failed: t('data.trash.recovery.readFailed'),
  })
  // Only the answer for this entry; the fields of a type no longer picked go at once, so Restore cannot send them.
  const answer = item && load.kind === 'ready' && load.value.entryId === item.id ? load.value : null
  const preview = answer
    ? answer.typeId === typeId
      ? answer.preview
      : { ...answer.preview, target: null }
    : null
  const readError = createError ?? (item && load.kind === 'error' ? load.message : null)

  // A new answer starts the mapping from its suggestions.
  if ((answer?.preview ?? null) !== mappedFor) {
    setMappedFor(answer?.preview ?? null)
    setMapping(answer?.preview.target ? initialMapping(answer.preview.target.suggested) : {})
  }

  function open(entry: TrashItem, privately = false) {
    creates.cancel()
    setCreating(false)
    setCreateError(null)
    setKeepPrivate(privately)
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
      ok: (made) => setTypeId(made.id),
      fail: (error) => setCreateError(errorText(error, t('data.trash.recovery.createFailed'))),
      done: () => setCreating(false),
    })
  }

  /** Restores into the picked type with the author's mapping. A refusal rejects, so the drawer keeps its message. */
  function restore(): Promise<TrashRecoveryRestored> {
    // Only the preview of the type now chosen: never one an older read left behind.
    if (!item || !preview?.target || preview.target.entityTypeId !== typeId) {
      return Promise.reject(new Error(t('data.trash.recovery.restoreFailed')))
    }
    return restoreWithType(
      universeId,
      item.id,
      preview.target.entityTypeId,
      toRequest(preview.sourceFields, mapping),
      keepPrivate,
    )
  }

  return {
    item,
    keepPrivate,
    preview,
    readError,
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
