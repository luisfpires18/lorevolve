// Run with `node --test trashSelectedRun.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { trashInChunks } from './src/lore/trashSelectedRun.ts'

const item = (key: string) => ({ key, label: key, payload: undefined })
const refused = (...rows: number[]) =>
  Object.assign(new Error('refused'), {
    status: 400,
    fieldErrors: Object.fromEntries(rows.map((row) => [`entityids[${row}]`, 'gone'])),
  })

test('every chunk moves: all done, progress counts rows', async () => {
  const items = Array.from({ length: 250 }, (_, i) => item(`e${i}`))
  const sizes: number[] = []
  const progress: number[] = []
  const run = await trashInChunks(
    items,
    async (ids) => void sizes.push(ids.length),
    (done) => progress.push(done),
  )
  assert.deepEqual(sizes, [100, 100, 50])
  assert.deepEqual(progress, [100, 200, 250])
  assert.equal(run.done.length, 250)
  assert.equal(run.failed.length + run.unprocessed.length + run.gone.length, 0)
})

test('a refused chunk names the gone rows, keeps its rest and the unsent chunks', async () => {
  const items = Array.from({ length: 250 }, (_, i) => item(`e${i}`))
  let call = 0
  const run = await trashInChunks(items, async () => {
    if (++call === 2) throw refused(0, 3)
  })
  assert.equal(run.done.length, 100)
  assert.deepEqual(
    run.gone.map((row) => row.key),
    ['e100', 'e103'],
  )
  assert.equal(run.failed.length, 100)
  assert.equal(run.unprocessed.length, 50)
})

test('an error with no row names nothing gone', async () => {
  const run = await trashInChunks([item('a')], async () => {
    throw new Error('offline')
  })
  assert.equal(run.gone.length, 0)
  assert.equal(run.failed.length, 1)
})

test('with erase, each chunk is moved then erased, in order', async () => {
  const items = Array.from({ length: 250 }, (_, i) => item(`e${i}`))
  const calls: string[] = []
  const run = await trashInChunks(
    items,
    async (ids) => void calls.push(`move ${ids.length}`),
    undefined,
    async (ids) => void calls.push(`erase ${ids.length}`),
  )
  assert.deepEqual(calls, ['move 100', 'erase 100', 'move 100', 'erase 100', 'move 50', 'erase 50'])
  assert.equal(run.done.length, 250)
  assert.equal(run.inTrash.length, 0)
})

test('an erase refused on chunk 2 leaves it in the Trash and stops the run', async () => {
  const items = Array.from({ length: 250 }, (_, i) => item(`e${i}`))
  let erases = 0
  const run = await trashInChunks(
    items,
    async () => undefined,
    undefined,
    async () => {
      if (++erases === 2) throw new Error('changed')
    },
  )
  assert.equal(run.done.length, 100)
  assert.equal(run.inTrash.length, 100)
  assert.equal(run.inTrash[0].key, 'e100')
  assert.equal(run.unprocessed.length, 50)
})

test('a move refused on chunk 2 never erases it and names the gone row', async () => {
  const items = Array.from({ length: 250 }, (_, i) => item(`e${i}`))
  let moves = 0
  let erases = 0
  const run = await trashInChunks(
    items,
    async () => {
      if (++moves === 2) throw refused(1)
    },
    undefined,
    async () => void erases++,
  )
  assert.equal(erases, 1)
  assert.deepEqual(
    run.gone.map((row) => row.key),
    ['e101'],
  )
  assert.equal(run.inTrash.length, 0)
  assert.equal(run.failed.length, 100)
  assert.equal(run.unprocessed.length, 50)
})

test('rows already in the Trash are only erased, never moved again', async () => {
  const items = Array.from({ length: 150 }, (_, i) => item(`e${i}`))
  const moved: string[] = []
  const erased: number[] = []
  const run = await trashInChunks(
    items,
    async (ids) => void moved.push(...ids),
    undefined,
    async (ids) => void erased.push(ids.length),
    new Set(items.slice(0, 100).map((row) => row.key)),
  )
  assert.equal(moved.length, 50)
  assert.deepEqual(erased, [100, 50])
  assert.equal(run.done.length, 150)
})
