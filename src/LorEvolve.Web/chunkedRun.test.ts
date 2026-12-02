// Run with `node --test chunkedRun.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { runInChunks } from './src/lib/chunkedRun.ts'

test('chunk 1 succeeds, chunk 2 is stale, chunk 3 is never sent', async () => {
  const items = ['a', 'b', 'c', 'd', 'e']
  const sent: string[][] = []
  const reports: Array<[number, boolean]> = []
  const stale = new Error('409')
  const result = await runInChunks(
    items,
    async (chunk) => {
      sent.push(chunk)
      if (sent.length === 2) throw stale
    },
    { size: 2, onChunk: (r) => reports.push([r.index, r.error !== undefined]) },
  )
  assert.deepEqual(sent, [
    ['a', 'b'],
    ['c', 'd'],
  ])
  assert.deepEqual(result.done, ['a', 'b'])
  assert.deepEqual(result.failed, ['c', 'd'])
  assert.deepEqual(result.unprocessed, ['e'])
  assert.equal(result.error, stale)
  assert.equal(result.done.length + result.failed.length + result.unprocessed.length, items.length)
  assert.deepEqual(reports, [
    [0, false],
    [1, true],
  ])
})

test('rows a chunk names as failed stay, the run goes on', async () => {
  const result = await runInChunks(
    ['a', 'b', 'c'],
    async (chunk) => (chunk.includes('b') ? ['b'] : []),
    { size: 2 },
  )
  assert.deepEqual(result.done, ['a', 'c'])
  assert.deepEqual(result.failed, ['b'])
  assert.deepEqual(result.unprocessed, [])
  assert.equal(result.error, undefined)
})

test('chunks are 100 by default', async () => {
  const sizes: number[] = []
  await runInChunks(
    Array.from({ length: 250 }, (_, i) => i),
    async (chunk) => void sizes.push(chunk.length),
  )
  assert.deepEqual(sizes, [100, 100, 50])
})
