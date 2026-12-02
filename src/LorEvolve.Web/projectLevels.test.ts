// Run with `node --test projectLevels.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  conflictLevels,
  currentVersionOf,
  levelChanges,
  levelKeyFor,
  levelRequest,
  rowsOf,
  writingRemovable,
  isWritingBuiltIn,
  type LevelRow,
  type ProjectLevel,
} from './src/projectEntities/levelRows.ts'

const word = (key: string) => key.charAt(0).toUpperCase() + key.slice(1)
const level = (
  id: string,
  key: string,
  order: number,
  label: string | null = null,
): ProjectLevel => ({
  id,
  key,
  label,
  order,
  isOptional: false,
})
const saved = [level('1', 'act', 0), level('2', 'sequence', 1, 'Chapter'), level('3', 'scene', 2)]
const fresh = (key: string, label: string): LevelRow => ({
  key,
  label,
  isOptional: false,
  usesWord: false,
})

test('a key is lowercase ASCII, accents dropped, 24 at most, with a suffix on a clash', () => {
  assert.equal(levelKeyFor('Ação Rápida!', []), 'acao-rapida')
  assert.equal(levelKeyFor('Café', []), 'cafe')
  assert.equal(levelKeyFor("Don't stop? - ok", []), 'don-t-stop-ok')
  assert.equal(levelKeyFor('  ', []), 'level')
  assert.equal(levelKeyFor('x'.repeat(40), []), 'x'.repeat(24))
  assert.equal(levelKeyFor('Act', ['act']), 'act-2')
  assert.equal(levelKeyFor('Act', ['act', 'act-2']), 'act-3')
  const long = 'y'.repeat(24)
  const next = levelKeyFor(long, [long])
  assert.equal(next.length, 24)
  assert.ok(next.endsWith('-2'))
})

test('rows come in order and show the built-in word for a level with no label', () => {
  const rows = rowsOf([saved[2], saved[0], saved[1]], word)
  assert.deepEqual(
    rows.map((row) => row.label),
    ['Act', 'Chapter', 'Scene'],
  )
  assert.deepEqual(
    rows.map((row) => row.usesWord),
    [true, false, true],
  )
})

test('the request sends a built-in word as empty and a new row without an id, clear of saved keys', () => {
  const rows = rowsOf(saved, word)
  const request = levelRequest(
    [...rows, fresh('new:1', 'Act')],
    ['act', 'sequence', 'scene', 'gone'],
    word,
  )
  assert.deepEqual(request[0], { id: '1', key: 'act', label: '', isOptional: false })
  assert.deepEqual(request[1], { id: '2', key: 'sequence', label: 'Chapter', isOptional: false })
  assert.deepEqual(request[3], { key: 'act-2', label: 'Act', isOptional: false })
  assert.equal('id' in request[3], false)
  // A built-in renamed keeps the new name.
  const renamed = rows.map((row) => (row.key === 'scene' ? { ...row, label: 'Shot list' } : row))
  assert.equal(levelRequest(renamed, [], word)[2].label, 'Shot list')
})

test('changes list added, removed, renamed, skippable and reordered levels by name', () => {
  const rows = rowsOf(saved, word)
  assert.deepEqual(levelChanges(saved, rows, word), {
    added: [],
    removed: [],
    renamed: [],
    skippable: [],
    reordered: false,
  })
  const draft = [{ ...rows[2], label: 'Shot', isOptional: true }, rows[0], fresh('new:1', 'Beat')]
  assert.deepEqual(levelChanges(saved, draft, word), {
    added: ['Beat'],
    removed: ['Chapter'],
    renamed: [{ from: 'Scene', to: 'Shot' }],
    skippable: ['Shot'],
    reordered: true,
  })
})

test('a refused save names its levels and a stale one its version', () => {
  const problem = { levels: [{ key: 'act', nodes: 3 }, { key: 7 }, null], currentVersion: 'v2' }
  assert.deepEqual(conflictLevels(problem), [{ key: 'act', nodes: 3 }])
  assert.deepEqual(conflictLevels(null), [])
  assert.equal(currentVersionOf(problem), 'v2')
  assert.equal(currentVersionOf({}), null)
})

test('a story keeps Chapter, Scene and Beat and their skip flags; Arc and custom levels may go', () => {
  assert.deepEqual(
    ['arc', 'chapter', 'scene', 'beat', 'speech', 'new:1'].map((key) => writingRemovable({ key })),
    [true, false, false, false, true, true],
  )
  assert.deepEqual(
    ['arc', 'chapter', 'scene', 'beat', 'speech', 'new:1'].map((key) => isWritingBuiltIn({ key })),
    [true, true, true, true, false, false],
  )
})
