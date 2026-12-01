// Run with `node --test permanentSteps.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { permanentSteps } from './src/trash/permanentSteps.ts'

test('the move runs once, then the erase', async () => {
  const calls: string[] = []
  const steps = permanentSteps(
    async () => void calls.push('trash'),
    async () => (calls.push('erase'), ['s1']),
  )
  assert.equal(steps.trashed(), false)
  assert.deepEqual(await steps.run(), ['s1'])
  assert.deepEqual(calls, ['trash', 'erase'])
  assert.equal(steps.trashed(), true)
})

test('a retry after a failed erase skips the move', async () => {
  const calls: string[] = []
  let fail = true
  const steps = permanentSteps(
    async () => void calls.push('trash'),
    async () => {
      calls.push('erase')
      if (fail) throw new Error('500')
      return []
    },
  )
  await assert.rejects(steps.run())
  assert.equal(steps.trashed(), true)
  fail = false
  await steps.run()
  assert.deepEqual(calls, ['trash', 'erase', 'erase'])
})

test('a failed move is not marked as moved, so a retry moves again', async () => {
  let attempts = 0
  const steps = permanentSteps(
    async () => {
      if (++attempts === 1) throw new Error('500')
    },
    async () => [],
  )
  await assert.rejects(steps.run())
  assert.equal(steps.trashed(), false)
  await steps.run()
  assert.equal(attempts, 2)
})
