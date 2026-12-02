// Run with `node --test storyWords.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { canUseArc, hasArc, renamedOr, storyWord } from './src/stories/storyWords.ts'

const levels = [
  { key: 'arc', label: null },
  { key: 'chapter', label: 'Sequence' },
  { key: 'scene', label: null },
]

test('storyWord is the author label, or null when the level has none or is missing', () => {
  assert.equal(storyWord(levels, 'chapter'), 'Sequence')
  assert.equal(storyWord(levels, 'scene'), null)
  assert.equal(storyWord(levels, 'beat'), null)
})

test('renamedOr keeps the built-in string for a level without a label', () => {
  const add = (label: string) => `Add ${label}`
  assert.equal(renamedOr(levels, 'scene', 'Add scene', add), 'Add scene')
  assert.equal(renamedOr([], 'chapter', 'Add chapter', add), 'Add chapter')
})

test('renamedOr uses the template with the label for a renamed level', () => {
  assert.equal(
    renamedOr(levels, 'chapter', 'Add chapter', (label) => `Add ${label}`),
    'Add Sequence',
  )
})

test('hasArc is false only when a read list lacks Arc', () => {
  assert.equal(hasArc(levels), true)
  assert.equal(hasArc(levels.filter((level) => level.key !== 'arc')), false)
  assert.equal(hasArc([]), true)
})

test('canUseArc needs a read that confirmed Arc: unread or failed (null) and an Arc-less list say no', () => {
  assert.equal(canUseArc(null), false)
  assert.equal(canUseArc([]), false)
  assert.equal(canUseArc(levels.filter((level) => level.key !== 'arc')), false)
  assert.equal(canUseArc(levels), true)
})

test('existing arcs stay grouped while the read is unread, so a failed read never hides content', () => {
  assert.equal(hasArc([]), true)
  assert.equal(canUseArc(null), false)
})
