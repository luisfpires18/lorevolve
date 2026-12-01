// Run with `node --test selectionState.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  addMany,
  drop,
  emptySelection,
  replaceAll,
  toggleItem,
  type SelectionItem,
} from './src/lib/selectionState.ts'

const item = (key: string): SelectionItem => ({ key, label: key, payload: key })
const keys = (state: ReadonlyMap<string, unknown>) => [...state.keys()]

test('two kinds that share an id stay distinct', () => {
  const lore = item('entry:7')
  const arc = item('arc:7')
  let state = toggleItem(emptySelection, lore)
  state = toggleItem(state, arc)
  assert.deepEqual(keys(state), ['entry:7', 'arc:7'])
  assert.deepEqual(keys(toggleItem(state, lore)), ['arc:7'])
  assert.deepEqual(keys(addMany(emptySelection, [lore, arc])), ['entry:7', 'arc:7'])
  assert.deepEqual(keys(replaceAll([lore, arc])), ['entry:7', 'arc:7'])
  assert.deepEqual(keys(drop(replaceAll([lore, arc]), ['entry:7'])), ['arc:7'])
})

test('Select page adds, Select all replaces, nothing mutates', () => {
  const first = addMany(emptySelection, [item('a')])
  const both = addMany(first, [item('b')])
  assert.deepEqual(keys(first), ['a'])
  assert.deepEqual(keys(both), ['a', 'b'])
  assert.deepEqual(keys(replaceAll([item('c')])), ['c'])
  assert.deepEqual(keys(drop(both, ['zzz'])), ['a', 'b'])
})
