// Run with `node --test typeFold.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  buildTypeTree,
  foldFor,
  nestedFor,
  shownNodes,
  withoutAncestors,
} from './src/lore/typeTree.ts'
import { typeSiblings } from './src/lore/typeSiblings.ts'

const type = (id: string, name: string, parentId: string | null, displayOrder = 0) => ({
  id,
  name,
  parentId,
  displayOrder,
})

// Runes > Material > Metal, Runes > Glyphs, and a second root, Places.
const tree = buildTypeTree([
  type('runes', 'Runes', null, 0),
  type('material', 'Material', 'runes', 0),
  type('metal', 'Metal', 'material', 0),
  type('glyphs', 'Glyphs', 'runes', 1),
  type('places', 'Places', null, 1),
])
const ids = (nodes: { type: { id: string } }[]) => nodes.map((node) => node.type.id)
const none = new Set<string>()

test('nothing folded shows every type in order', () => {
  assert.deepEqual(ids(shownNodes(tree, none)), ['runes', 'material', 'metal', 'glyphs', 'places'])
})

test('folding a middle type hides only what is under it', () => {
  assert.deepEqual(ids(shownNodes(tree, new Set(['material']))), [
    'runes',
    'material',
    'glyphs',
    'places',
  ])
})

test('folding a root hides its whole branch and leaves the other root', () => {
  assert.deepEqual(ids(shownNodes(tree, new Set(['runes']))), ['runes', 'places'])
})

test('siblings fold independently, and unfolding keeps an inner fold', () => {
  assert.deepEqual(ids(shownNodes(tree, new Set(['glyphs', 'material']))), [
    'runes',
    'material',
    'glyphs',
    'places',
  ])
  const afterUnfold = shownNodes(tree, new Set(['material']))
  assert.equal(
    afterUnfold.some((node) => node.type.id === 'metal'),
    false,
  )
})

test('a search shows matches with the types above them, under a folded parent', () => {
  const folded = new Set(['runes'])
  assert.deepEqual(ids(shownNodes(tree, folded, 'metal')), ['runes', 'material', 'metal'])
  assert.deepEqual([...folded], ['runes'])
  assert.deepEqual(ids(shownNodes(tree, folded, '')), ['runes', 'places'])
})

test('a search ignores case and surrounding spaces, and may match nothing', () => {
  assert.deepEqual(ids(shownNodes(tree, none, '  GLYPH ')), ['runes', 'glyphs'])
  assert.deepEqual(ids(shownNodes(tree, none, 'zzz')), [])
})

test('withoutAncestors opens exactly the type and the types above it', () => {
  const folded = new Set(['runes', 'material', 'places'])
  assert.deepEqual([...withoutAncestors(tree, folded, 'material')], ['places'])
  assert.equal(withoutAncestors(tree, folded, null), folded)
  assert.equal(withoutAncestors(tree, folded, 'unknown'), folded)
})

test('lastOf stops at a folded type', () => {
  const runes = tree.byId.get('runes')!
  assert.equal(typeSiblings({ tree }).lastOf(runes).type.id, 'glyphs')
  assert.equal(typeSiblings({ tree, collapsed: new Set(['runes']) }).lastOf(runes).type.id, 'runes')
})

test('a row draws a toggle, a spacer, or nothing while searching or in a flat list', () => {
  const opened = { collapsed: new Set(['runes']), searching: false }
  assert.deepEqual(nestedFor(tree, tree.byId.get('runes')!, opened), {
    open: false,
    count: 2,
    name: 'Runes',
  })
  assert.equal(nestedFor(tree, tree.byId.get('places')!, opened), null)
  assert.equal(nestedFor(tree, tree.byId.get('runes')!, { ...opened, searching: true }), undefined)
  assert.equal(nestedFor(tree, tree.byId.get('places')!, { ...opened, searching: true }), undefined)
  const flat = buildTypeTree([type('a', 'A', null), type('b', 'B', null)])
  assert.equal(nestedFor(flat, flat.byId.get('a')!, opened), undefined)
})

test('another scope starts open with no text, at once', () => {
  const state = { scope: 'one', collapsed: new Set(['runes']), query: 'metal' }
  assert.equal(foldFor(state, 'one'), state)
  const other = foldFor(state, 'two')
  assert.equal(other.scope, 'two')
  assert.equal(other.collapsed.size, 0)
  assert.equal(other.query, '')
})
