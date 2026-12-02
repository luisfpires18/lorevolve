// Run with `node --test nodePath.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { nodePath } from './src/stories/nodePath.ts'

const node = (id: string, level: string, parentId: string | null, title: string | null = id) => ({
  id,
  parentId,
  level,
  title,
  summary: null,
  bodyLength: 0,
  sortOrder: 0,
  version: 1,
  beatId: 'beat-1',
})

const tree = (nodes: ReturnType<typeof node>[]) => ({
  format: 'writing',
  levels: [],
  roots: ['arc', 'chapter'],
  children: { beat: ['speech'], speech: ['line'] },
  nodes,
})

const named = (ancestor: { level: string; title: string | null }) =>
  ancestor.title ?? `Untitled ${ancestor.level}`

test('a node right under a beat reads its scene and beat', () => {
  const speech = node('s1', 'speech', null, 'Opening')
  assert.deepEqual(nodePath(tree([speech]), speech, 'The Gate', 'Arrival', named), [
    'The Gate',
    'Arrival',
  ])
})

test('a nested node names every node above it, top first', () => {
  const speech = node('s1', 'speech', null, 'Opening')
  const line = node('l1', 'line', 's1', 'First')
  const word = node('w1', 'line', 'l1', null)
  assert.deepEqual(nodePath(tree([speech, line, word]), word, 'The Gate', 'Arrival', named), [
    'The Gate',
    'Arrival',
    'Opening',
    'First',
  ])
})

test('an untitled ancestor is named by the given words', () => {
  const speech = node('s1', 'speech', null, null)
  const line = node('l1', 'line', 's1')
  assert.deepEqual(nodePath(tree([speech, line]), line, 'Scene', 'Beat', named), [
    'Scene',
    'Beat',
    'Untitled speech',
  ])
})

test('a parent missing from the tree ends the path', () => {
  const line = node('l1', 'line', 'gone')
  assert.deepEqual(nodePath(tree([line]), line, 'Scene', 'Beat', named), ['Scene', 'Beat'])
})
