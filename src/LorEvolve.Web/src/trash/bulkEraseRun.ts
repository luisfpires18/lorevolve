import { runInChunks, type ChunkedResult } from '../lib/chunkedRun.ts'
import type { SelectionItem } from '../lib/selectionState.ts'
import type { TrashBulkErased, TrashKindValue } from './types.ts'

/** A Trash row's identity and name: what the selection holds for it, on any page. */
export type TrashRef = { kind: TrashKindValue; id: string; name: string }
export type TrashSelected = SelectionItem<TrashRef>

/** A row's identity: an id is only unique within its kind. */
export function keyOf(item: { kind: TrashKindValue; id: string }) {
  return `${item.kind}:${item.id}`
}

/** A row (from the page or from `trash/keys`) as the selection keeps it. */
export function toSelected({ kind, id, name }: TrashRef): TrashSelected {
  return { key: keyOf({ kind, id }), label: name, payload: { kind, id, name } }
}

/** The bulk-delete request rows, from the selected payloads: each row goes with its own kind, never parsed from a key. */
export function eraseItems(rows: readonly TrashSelected[]) {
  return rows.map(({ payload }) => ({ kind: payload.kind, id: payload.id }))
}

export type EraseRun = ChunkedResult<TrashSelected> & { erased: TrashBulkErased }

/**
 * Erases the selection a chunk at a time; each chunk is one request, every row or none. The first refused chunk stops the
 * run: it and every chunk after it stay with the caller. `erased` adds up what the server answered for the chunks that went.
 */
export async function eraseInChunks(
  rows: readonly TrashSelected[],
  send: (items: ReturnType<typeof eraseItems>) => Promise<TrashBulkErased>,
): Promise<EraseRun> {
  const erased: TrashBulkErased = { deleted: 0, erasedEntryIds: [], erasedSceneIds: [] }
  const result = await runInChunks(rows, async (chunk) => {
    const answer = await send(eraseItems(chunk))
    erased.deleted += answer.deleted
    erased.erasedEntryIds.push(...answer.erasedEntryIds)
    erased.erasedSceneIds.push(...answer.erasedSceneIds)
  })
  return { ...result, erased }
}

/** After a stopped run: which of the rows still selected the Trash no longer holds (`gone`), and which it does. */
export function reconcile(rows: readonly TrashSelected[], trash: readonly TrashRef[]) {
  const held = new Set(trash.map(keyOf))
  return {
    gone: rows.filter((row) => !held.has(row.key)),
    kept: rows.filter((row) => held.has(row.key)),
  }
}
