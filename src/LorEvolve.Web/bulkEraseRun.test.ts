// Run with `node --test bulkEraseRun.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { addMany, drop, type SelectionState } from './src/lib/selectionState.ts'
import {
  eraseInChunks,
  eraseItems,
  reconcile,
  toSelected,
  type TrashRef,
} from './src/trash/bulkEraseRun.ts'

const ENTRY = 0
const SCENE = 3
const ref = (kind: 0 | 3, id: string): TrashRef => ({ kind, id, name: `${kind}-${id}` })
const rows = (count: number, from = 0) =>
  Array.from({ length: count }, (_, i) => toSelected(ref(ENTRY, `e${from + i}`)))
const changed = () => Object.assign(new Error('changed'), { status: 409 })
const answer = (items: { id: string }[]) => ({
  deleted: items.length,
  erasedEntryIds: items.map((item) => item.id),
  erasedSceneIds: [],
})

test('two kinds sharing an id stay two rows, and each is erased by its own kind across pages 1 and 2', () => {
  const page1 = [ref(ENTRY, 'same'), ref(ENTRY, 'a')].map(toSelected)
  const page2 = [ref(SCENE, 'same'), ref(SCENE, 'b')].map(toSelected)
  const selection = addMany(addMany(new Map() as SelectionState<TrashRef>, page1), page2)
  assert.equal(selection.size, 4)
  assert.deepEqual(eraseItems([...selection.values()]), [
    { kind: ENTRY, id: 'same' },
    { kind: ENTRY, id: 'a' },
    { kind: SCENE, id: 'same' },
    { kind: SCENE, id: 'b' },
  ])
  const left = drop(selection, [toSelected(ref(SCENE, 'same')).key])
  assert.equal(left.has(toSelected(ref(ENTRY, 'same')).key), true)
  assert.equal(left.size, 3)
})

test('chunk 1 erased, chunk 2 refused with 409, chunk 3 unprocessed; reconcile drops exactly the two gone rows', async () => {
  const selected = rows(250)
  const sizes: number[] = []
  let call = 0
  const run = await eraseInChunks(selected, async (items) => {
    sizes.push(items.length)
    if (++call === 2) throw changed()
    return answer(items)
  })
  assert.deepEqual(sizes, [100, 100])
  assert.equal(run.done.length, 100)
  assert.equal(run.erased.deleted, 100)
  assert.equal(run.failed.length, 100)
  assert.equal(run.unprocessed.length, 50)
  assert.equal((run.error as { status: number }).status, 409)

  // The reread Trash no longer holds two rows of chunk 2.
  const stopped = [...run.failed, ...run.unprocessed]
  const trash = stopped
    .map((row) => row.payload)
    .filter((row) => row.id !== 'e105' && row.id !== 'e150')
  const { gone, kept } = reconcile(stopped, trash)
  assert.deepEqual(
    gone.map((row) => row.payload.id),
    ['e105', 'e150'],
  )
  assert.equal(kept.length, 148)
  assert.equal(run.done.length + gone.length + kept.length, selected.length)
})

test('a single chunk refused with 409 erases nothing and keeps every row for the reconcile', async () => {
  const run = await eraseInChunks(rows(3), async () => {
    throw changed()
  })
  assert.equal(run.done.length, 0)
  assert.equal(run.erased.deleted, 0)
  assert.equal(run.failed.length, 3)
  assert.equal(run.unprocessed.length, 0)
})
