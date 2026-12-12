// Run with `node --test localDrafts.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { draftKey } from './src/lib/localDrafts.ts'

const scope = { accountId: 'acc', universeId: 'uni', kind: 'article', contentId: 'c1' } as const

test('a key is its four parts joined by slashes', () => {
  assert.equal(draftKey(scope), 'acc/uni/article/c1')
})

test('no universe never collides with a real one', () => {
  const none = draftKey({ ...scope, universeId: null })
  assert.equal(none, 'acc/~/article/c1')
  assert.notEqual(none, draftKey(scope))
})

test('a slash in a part is encoded so parts cannot run together', () => {
  assert.equal(draftKey({ ...scope, contentId: 'a/b' }), 'acc/uni/article/a%2Fb')
  assert.notEqual(
    draftKey({ ...scope, accountId: 'a/b', universeId: 'c' }),
    draftKey({ ...scope, accountId: 'a', universeId: 'b/c' }),
  )
})
