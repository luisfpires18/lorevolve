import { useState } from 'react'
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
  const [preview, setPreview] = useState<TrashTypeRecoveryPreview | null>(null)
  const [readError, setReadError] = useState<string | null>(null)
  const [mode, setMode] = useState<RecoveryMode>('move')
  const [typeId, setTypeId] = useState('')
  const [newName, setNewName] = useState('')
  const [creating, setCreating] = useState(false)
  const [mapping, setMapping] = useState<RecoveryMapping>({})
  // Reads overlap when the author changes the type quickly: only the newest may land.
  const [reads] = useState(latestOnly)
  const [creates] = useState(latestOnly)

  async function read(entry: TrashItem, entityTypeId?: string) {
    const ticket = reads.next()
    setReadError(null)
    try {
      const next = await typeRecovery(universeId, entry.id, entityTypeId)
      if (!reads.isCurrent(ticket)) return null
      setPreview(next)
      setMapping(next.target ? initialMapping(next.target.suggested) : {})
      return next
    } catch (error: unknown) {
      if (reads.isCurrent(ticket))
        setReadError(errorText(error, t('data.trash.recovery.readFailed')))
      return null
    }
  }

  function open(entry: TrashItem, privately = false) {
    creates.cancel()
    setKeepPrivate(privately)
    setCreating(false)
    setItem(entry)
    setPreview(null)
    setMode('move')
    setTypeId('')
    setMapping({})
    setNewName(entry.entityTypeName ?? '')
    void read(entry)
  }

  function close() {
    reads.cancel()
    creates.cancel()
    setCreating(false)
    setItem(null)
    setPreview(null)
  }

  function pickType(id: string) {
    // A create still pending must not override this choice when it lands.
    creates.cancel()
    setCreating(false)
    setTypeId(id)
    setMapping({})
    // The previous type's fields go at once, so Restore cannot send them while the new ones load.
    setPreview((current) => (current ? { ...current, target: null } : current))
    if (item) void read(item, id || undefined)
  }

  function switchMode(next: RecoveryMode) {
    setMode(next)
    pickType('')
  }

  /** "Create another type": the copy is made now, and the entry stays in the Trash until Restore. */
  async function createType() {
    if (!item || creating) return
    setCreating(true)
    setReadError(null)
    // Its own gate: the follow-up read bumps `reads`, and a closed drawer or another entry cancels this one whole.
    await runLatest(creates, () => createRecoveryType(universeId, item.id, newName.trim()), {
      ok: async (made) => {
        setTypeId(made.id)
        await read(item, made.id)
      },
      fail: (error) => setReadError(errorText(error, t('data.trash.recovery.createFailed'))),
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
