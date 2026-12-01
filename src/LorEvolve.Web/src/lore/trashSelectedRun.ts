import { runInChunks, type ChunkedResult } from '../lib/chunkedRun.ts'
import type { SelectionItem } from '../lib/selectionState.ts'

export type TrashItem = SelectionItem<undefined>
export type TrashRun = ChunkedResult<TrashItem> & {
  /** Refused as already gone (`entityIds[i]`): not in Lore any more, so they leave the selection too. */
  gone: TrashItem[]
  /** Erase mode: moved to the Trash but refused by the erase, so they are in the Trash, not in Lore. They stay selected. */
  inTrash: TrashItem[]
}

/** The rows of a refused chunk the server named: its `entityIds[i]` errors, by position in what was sent. */
function goneRows(error: unknown, chunk: TrashItem[]): TrashItem[] {
  // An ApiError, read by shape so this file stays free of the app's fetch code (and testable on its own).
  const { status, fieldErrors } = (error ?? {}) as {
    status?: number
    fieldErrors?: Record<string, string>
  }
  if (status !== 400 || !fieldErrors) return []
  return Object.keys(fieldErrors).flatMap((key) => {
    const row = /^entityids\[(\d+)\]$/i.exec(key)
    const item = row ? chunk[Number(row[1])] : undefined
    return item ? [item] : []
  })
}

/**
 * Moves the entries to the Trash a chunk at a time (all or nothing within a chunk). A refused chunk stops the run; the
 * rows it named as already gone are returned in `gone`, the rest of it and everything not yet sent stay with the caller.
 * With `erase`, each chunk is moved and then erased for good (so a failure leaves at most one chunk in the Trash); a chunk
 * moved but not erased is returned in `inTrash`; pass their keys as `inTrashKeys` on the next run so they are only erased,
 * not moved again.
 */
export async function trashInChunks(
  items: readonly TrashItem[],
  removeMany: (ids: string[]) => Promise<void>,
  onProgress?: (done: number, total: number) => void,
  erase?: (ids: string[]) => Promise<void>,
  inTrashKeys?: ReadonlySet<string>,
): Promise<TrashRun> {
  const gone: TrashItem[] = []
  const inTrash: TrashItem[] = []
  let sent = 0
  const result = await runInChunks(items, async (chunk) => {
    const toMove = chunk.filter((item) => !inTrashKeys?.has(item.key))
    try {
      if (toMove.length > 0) await removeMany(toMove.map((item) => item.key))
    } catch (error) {
      gone.push(...goneRows(error, toMove))
      throw error
    }
    if (erase) {
      try {
        await erase(chunk.map((item) => item.key))
      } catch (error) {
        inTrash.push(...chunk)
        throw error
      }
    }
    sent += chunk.length
    onProgress?.(sent, items.length)
  })
  return { ...result, gone, inTrash }
}
