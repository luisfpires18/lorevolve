import { runInChunks, type ChunkedResult } from '../lib/chunkedRun.ts'
import type { SelectionItem } from '../lib/selectionState.ts'

export type TrashItem = SelectionItem<undefined>
export type TrashRun = ChunkedResult<TrashItem> & {
  /** Refused as already gone (`entityIds[i]`): not in Lore any more, so they leave the selection too. */
  gone: TrashItem[]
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
 */
export async function trashInChunks(
  items: readonly TrashItem[],
  removeMany: (ids: string[]) => Promise<void>,
  onProgress?: (done: number, total: number) => void,
): Promise<TrashRun> {
  const gone: TrashItem[] = []
  let sent = 0
  const result = await runInChunks(items, async (chunk) => {
    try {
      await removeMany(chunk.map((item) => item.key))
    } catch (error) {
      gone.push(...goneRows(error, chunk))
      throw error
    }
    sent += chunk.length
    onProgress?.(sent, items.length)
  })
  return { ...result, gone }
}
