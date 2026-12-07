import assert from 'node:assert/strict'
import { test } from 'node:test'
import { collectionRowIds } from './src/projects/collectionRowIds.ts'

test('collection row ids are the ones the screens and specs have always used', () => {
  assert.deepEqual(collectionRowIds('saga', '7'), {
    row: 'saga-7',
    up: 'saga-7-up',
    down: 'saga-7-down',
    edit: 'saga-edit-7',
    del: 'saga-delete-7',
    remove: 'saga-remove-7',
    menu: 'saga-actions-7',
  })
  assert.equal(collectionRowIds('comic-collection', '7').menu, 'comic-collection-actions-7')
})
