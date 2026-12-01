import { useState } from 'react'
import { errorText } from '../lib/errorText'
import { t } from '../i18n'
import { createRecoveryType, restoreWithType, typeRecovery } from './api'
import { initialMapping, toRequest, type RecoveryMapping } from './trashTypeMapping'
import type { TrashItem, TrashRecoveryRestored, TrashTypeRecoveryPreview } from './types'

export type RecoveryMode = 'move' | 'create'

/**
 * Restoring a trashed entry whose type was deleted (#610): which entry, what it holds, the way back the author chose
 * (Move to existing type or Create another type), the picked type and where each field goes. Nothing is restored until
 * `restore`; closing at any step leaves the entry in the Trash.
 */
export function useTypeRecovery(universeId: string) {
  const [item, setItem] = useState<TrashItem | null>(null)
  const [preview, setPreview] = useState<TrashTypeRecoveryPreview | null>(null)
  const [readError, setReadError] = useState<string | null>(null)
  const [mode, setMode] = useState<RecoveryMode>('move')
  const [typeId, setTypeId] = useState('')
  const [newName, setNewName] = useState('')
  const [creating, setCreating] = useState(false)
  const [mapping, setMapping] = useState<RecoveryMapping>({})

  async function read(entry: TrashItem, entityTypeId?: string) {
    setReadError(null)
    try {
      const next = await typeRecovery(universeId, entry.id, entityTypeId)
      setPreview(next)
      setMapping(next.target ? initialMapping(next.target.suggested) : {})
      return next
    } catch (error: unknown) {
      setReadError(errorText(error, t('data.trash.recovery.readFailed')))
      return null
    }
  }

  function open(entry: TrashItem) {
    setItem(entry)
    setPreview(null)
    setMode('move')
    setTypeId('')
    setMapping({})
    setNewName(entry.entityTypeName ?? '')
    void read(entry)
  }

  function close() {
    setItem(null)
    setPreview(null)
  }

  function pickType(id: string) {
    setTypeId(id)
    setMapping({})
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
    try {
      const made = await createRecoveryType(universeId, item.id, newName.trim())
      setTypeId(made.id)
      await read(item, made.id)
    } catch (error: unknown) {
      setReadError(errorText(error, t('data.trash.recovery.createFailed')))
    } finally {
      setCreating(false)
    }
  }

  /** Restores into the picked type with the author's mapping. A refusal rejects, so the drawer keeps its message. */
  function restore(): Promise<TrashRecoveryRestored> {
    if (!item || !preview?.target) return Promise.reject(new Error('Nothing to restore.'))
    return restoreWithType(
      universeId,
      item.id,
      preview.target.entityTypeId,
      toRequest(preview.sourceFields, mapping),
    )
  }

  return {
    item,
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
