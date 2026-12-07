// Run with `node --test scriptParts.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createServer } from 'vite'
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

const tree = (nodes: ReturnType<typeof node>[]) => ({
  format: 'feature-film',
  levels,
  roots: ['act'],
  children: {},
  nodes,
})

test('an untitled node reads its level label in its part and group, else the built-in word', async () => {
  // `scriptParts` is TSX, which Node cannot load by itself, so Vite loads the production modules.
  const vite = await createServer({
    configFile: false,
    logLevel: 'error',
    server: { middlewareMode: true, ws: false, watch: null },
  })
  try {
    const { scriptParts } = await vite.ssrLoadModule('/src/projectEntities/scriptParts.tsx')
    const { levelNames } = await vite.ssrLoadModule('/src/projectEntities/levelWords.ts')
    const [group] = scriptParts({
      tree: tree([node('a', 'act', null, null), node('s', 'scene', 'a', null)]),
      scriptPath: '/script',
      names: levelNames(levels),
    })
    assert.equal(group.label.props.children, 'Untitled Movement')
    assert.deepEqual(
      group.parts.map((part: { title: string }) => part.title),
      ['Untitled Movement', 'Untitled scene'],
    )
  } finally {
    await vite.close()
  }
})

test('single top nodes share one unnamed group and no node is listed twice', () => {
  const groups = scriptGroups(
    tree([
      node('a', 'scene', null, 'A'),
      node('b', 'scene', null, 'B'),
      node('c', 'act', null, 'C'),
      node('d', 'scene', 'c', 'D'),
      node('e', 'scene', null, 'E'),
    ]),
    (each) => each.title!,
  )
  assert.deepEqual(
    groups.map((group) => [group.label, group.parts.map((part) => part.node.id)]),
    [
      [undefined, ['a', 'b']],
      ['C', ['c', 'd']],
      [undefined, ['e']],
    ],
  )
})
