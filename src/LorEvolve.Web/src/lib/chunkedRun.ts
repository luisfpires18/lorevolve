/** The server takes at most this many rows in one bulk call. */
export const CHUNK_SIZE = 100

export type ChunkReport<T> = { index: number; total: number; items: T[]; error?: unknown }
export type ChunkedResult<T> = {
  /** Processed: safe to drop from the selection. */
  done: T[]
  /** Not processed: the failed chunk, plus rows the server named as failed. Stay selected. */
  failed: T[]
  /** Never sent, because an earlier chunk failed. Stay selected. */
  unprocessed: T[]
  /** The error that stopped the run, when one did (a 409 for a stale selection, for example). */
  error?: unknown
}

/**
 * Runs `send` over the items in chunks, one after another, and stops at the first chunk that throws. `send` may
 * return the rows of its chunk that failed. Reports each chunk through `onChunk`. Never throws.
 */
export async function runInChunks<T>(
  items: readonly T[],
  send: (chunk: T[]) => Promise<readonly T[] | void>,
  {
    size = CHUNK_SIZE,
    onChunk,
  }: { size?: number; onChunk?: (report: ChunkReport<T>) => void } = {},
): Promise<ChunkedResult<T>> {
  const chunks: T[][] = []
  for (let i = 0; i < items.length; i += size) chunks.push(items.slice(i, i + size))
  const result: ChunkedResult<T> = { done: [], failed: [], unprocessed: [] }
  for (const [index, chunk] of chunks.entries()) {
    try {
      const rejected = (await send(chunk)) ?? []
      result.failed.push(...rejected)
      result.done.push(...chunk.filter((item) => !rejected.includes(item)))
      onChunk?.({ index, total: chunks.length, items: chunk })
    } catch (error) {
      result.failed.push(...chunk)
      result.unprocessed.push(...chunks.slice(index + 1).flat())
      result.error = error
      onChunk?.({ index, total: chunks.length, items: chunk, error })
      break
    }
  }
  return result
}
