// Run with `node --test scriptParts.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { levelName } from './src/projectEntities/levelRows.ts'
import { scriptGroups } from './src/projectEntities/scriptGroups.ts'

const node = (id: string, level: string, parentId: string | null, title: string | null) => ({
  id,
  parentId,
  level,
  title,
  summary: null,
  bodyLength: 0,
  sortOrder: 0,
  version: 1,
  canonStatus: 0 as const,
})

const levels = [
  { id: '1', key: 'act', label: 'Movement', isOptional: false },
  { id: '2', key: 'scene', label: null, isOptional: false },
]

// The same rule `nameOf` and `levelNames` follow, with plain English in place of the dictionary.
const title = (each: { level: string; title: string | null }) =>
  each.title ??
  `Untitled ${levelName(
    levels.find((level) => level.key === each.level)!,
    (key) => key,
  )}`

const groupsOf = (nodes: ReturnType<typeof node>[]) =>
  scriptGroups({ format: 'feature-film', levels, roots: ['act'], children: {}, nodes }, title)

test('an untitled node reads its level label in its part and group, else the built-in word', () => {
  const [group] = groupsOf([node('a', 'act', null, null), node('s', 'scene', 'a', null)])
  assert.equal(group.label, 'Untitled Movement')
  assert.deepEqual(
    group.parts.map((part) => part.title),
    ['Untitled Movement', 'Untitled scene'],
  )
})

test('single top nodes share one unnamed group and no node is listed twice', () => {
  const groups = groupsOf([
    node('a', 'scene', null, 'A'),
    node('b', 'scene', null, 'B'),
    node('c', 'act', null, 'C'),
    node('d', 'scene', 'c', 'D'),
    node('e', 'scene', null, 'E'),
  ])
  assert.deepEqual(
    groups.map((group) => [group.label, group.parts.map((part) => part.node.id)]),
    [
      [undefined, ['a', 'b']],
      ['C', ['c', 'd']],
      [undefined, ['e']],
    ],
  )
})
