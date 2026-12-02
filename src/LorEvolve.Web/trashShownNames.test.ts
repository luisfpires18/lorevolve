// Run with `node --test trashShownNames.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { shownNames } from './src/trash/shownNames.ts'

const rows = (n: number, name = 'row') =>
  Array.from({ length: n }, (_, i) => ({ name: `${name}${i}` }))

test('5 or fewer named rows: all shown, no more line', () => {
  for (const n of [0, 3, 5]) {
    const r = shownNames(rows(n), n)
    assert.equal(r.shown.length, n)
    assert.equal(r.more, 0)
  }
})

test('6 and 300 rows: first 5 shown, rest counted', () => {
  assert.deepEqual(shownNames(rows(6), 6).more, 1)
  const r = shownNames(rows(300), 300)
  assert.equal(r.shown.length, 5)
  assert.equal(r.more, 295)
})

test('unnamed rows are skipped; the count still follows the formula', () => {
  const items = [{ name: '' }, { name: 'a' }, { name: '   ' }, { name: 'b' }]
  const r = shownNames(items, items.length)
  assert.deepEqual(
    r.shown.map((i) => i.name),
    ['a', 'b'],
  )
  assert.equal(r.more, 2)
})

test('no row has a name: no list, no more line', () => {
  const r = shownNames(
    rows(300, '').map(() => ({ name: '' })),
    300,
  )
  assert.equal(r.shown.length, 0)
  assert.equal(r.more, 0)
})

test('a whitespace-only name is absent from shown', () => {
  const r = shownNames([{ name: '   ' }, { name: '\t' }, { name: 'x' }], 3)
  assert.deepEqual(r.shown, [{ name: 'x' }])
  assert.equal(r.more, 2)
})
