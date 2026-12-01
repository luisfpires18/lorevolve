// Run with `node --test recoveryPublication.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { recoveryPrivacy, recoveryStart } from './src/trash/recoveryPublication.ts'

test('a selected entry asks the publication question first, only for someone who can publish', () => {
  assert.equal(recoveryStart(true, true), 'confirm')
  assert.equal(recoveryStart(true, false), 'recover')
  assert.equal(recoveryStart(false, true), 'recover')
})

test('restore private is carried by the recovery request, and a user without publish is told it is private', () => {
  assert.equal(recoveryPrivacy(true, true, true), 'keptPrivate')
  assert.equal(recoveryPrivacy(true, true, false), null)
  assert.equal(recoveryPrivacy(true, false, false), 'restoredPrivately')
  assert.equal(recoveryPrivacy(false, false, false), null)
})
