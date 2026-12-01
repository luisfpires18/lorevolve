// Run with `node --test trashTypeMapping.test.ts` (Node 22.18+ strips the types itself).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  choicesFor,
  initialMapping,
  latestOnly,
  runLatest,
  mappingState,
  previewFor,
  toRequest,
  type RecoveryAnswer,
} from './src/trash/trashTypeMapping.ts'
import type {
  TrashRecoverySourceField,
  TrashRecoveryTargetField,
  TrashTypeRecoveryPreview,
} from './src/trash/types.ts'

const TEXT = 0
const IMAGE = 8
const source = (id: string, kind = TEXT, hasPicture = false): TrashRecoverySourceField => ({
  id,
  name: id,
  kind,
  value: null,
  optionTexts: [],
  linkTargetTypeId: null,
  hasPicture,
})
const target = (id: string, kind = TEXT, isRequired = false): TrashRecoveryTargetField => ({
  id,
  name: id,
  kind,
  isRequired,
  options: [],
  linkTargetTypeId: null,
})

const sources = [source('hull'), source('crest', IMAGE, true)]
const targets = [target('wood'), target('flag', TEXT, true), target('badge', IMAGE)]

test('a complete mapping can restore and says which pictures go for good', () => {
  const state = mappingState(sources, targets, { hull: 'flag', crest: null })
  assert.equal(state.canRestore, true)
  assert.deepEqual(
    state.picturesLost.map((field) => field.id),
    ['crest'],
  )
  assert.deepEqual(toRequest(sources, { hull: 'flag', crest: null }), [
    { fromFieldId: 'hull', toFieldId: 'flag' },
    { fromFieldId: 'crest', toFieldId: null },
  ])
})

test('an undecided field or a target chosen twice waits', () => {
  const start = initialMapping([{ fromFieldId: 'hull', toFieldId: 'flag' }])
  const undecided = mappingState(sources, targets, start)
  assert.equal(undecided.canRestore, false)
  assert.deepEqual(
    undecided.undecided.map((field) => field.id),
    ['crest'],
  )

  const doubled = mappingState([source('hull'), source('keel')], targets, {
    hull: 'flag',
    keel: 'flag',
  })
  assert.equal(doubled.doubled, true)
  assert.equal(doubled.canRestore, false)
})

test('a required target field nothing fills blocks the restore', () => {
  const state = mappingState(sources, targets, { hull: 'wood', crest: 'badge' })
  assert.deepEqual(
    state.requiredMissing.map((field) => field.id),
    ['flag'],
  )
  assert.equal(state.canRestore, false)
})

test('a source field is offered same-kind targets only', () => {
  assert.deepEqual(
    choicesFor(sources[1], targets).map((field) => field.id),
    ['badge'],
  )
})

test('an older read that answers late does not land, and none lands after close', () => {
  const reads = latestOnly()
  const first = reads.next()
  const second = reads.next()
  assert.equal(reads.isCurrent(first), false)
  assert.equal(reads.isCurrent(second), true)
  reads.cancel()
  assert.equal(reads.isCurrent(second), false)
})

test('a create still pending when another entry opens does not land', () => {
  const reads = latestOnly()
  const creating = reads.next()
  const otherEntry = reads.next()
  assert.equal(reads.isCurrent(creating), false)
  assert.equal(reads.isCurrent(otherEntry), true)
})

test('a create that fails after the drawer closed leaves no message and no busy change', async () => {
  const gate = latestOnly()
  const seen: string[] = []
  const run = runLatest(gate, () => Promise.reject(new Error('boom')), {
    ok: () => void seen.push('ok'),
    fail: () => void seen.push('fail'),
    done: () => void seen.push('done'),
  })
  gate.cancel()
  await run
  assert.deepEqual(seen, [])
})

test('a create finishing late cannot clear the busy state of a newer create', async () => {
  const gate = latestOnly()
  const seen: string[] = []
  let release: () => void = () => {}
  const slow = runLatest(gate, () => new Promise<void>((resolve) => (release = resolve)), {
    ok: () => void seen.push('old ok'),
    fail: () => void seen.push('old fail'),
    done: () => void seen.push('old done'),
  })
  const newer = runLatest(gate, () => Promise.resolve(), {
    ok: () => void seen.push('new ok'),
    fail: () => void seen.push('new fail'),
    done: () => void seen.push('new done'),
  })
  await newer
  release()
  await slow
  assert.deepEqual(seen, ['new ok', 'new done'])
})

test('a create still pending when the author picks another type or mode does not land', async () => {
  const gate = latestOnly()
  const seen: string[] = []
  let release: () => void = () => {}
  const pending = runLatest(gate, () => new Promise<void>((resolve) => (release = resolve)), {
    ok: () => void seen.push('ok'),
    fail: () => void seen.push('fail'),
    done: () => void seen.push('done'),
  })
  gate.cancel() // pickType and switchMode cancel the create gate
  release()
  await pending
  assert.deepEqual(seen, [])
})

test('a field the picked type has no place for stays listed whatever is chosen', () => {
  const rig = { ...source('rig', 3), optionTexts: ['Brig'] }
  const sloop = { ...target('sloopRig', 3), options: ['Sloop'] }
  const brig = { ...target('brigRig', 3), options: ['brig'] }
  assert.deepEqual(
    choicesFor(rig, [sloop, brig]).map((field) => field.id),
    ['brigRig'],
  )

  const all = [...sources, rig]
  for (const mapping of [{}, { hull: 'wood', crest: null, rig: null }]) {
    const state = mappingState(all, [target('wood'), sloop], mapping)
    assert.deepEqual(
      state.incompatible.map((field) => field.id),
      ['crest', 'rig'],
    )
  }
})

const answer = (round: number, typeId: string | null): RecoveryAnswer => ({
  entryId: 'wren',
  round,
  preview: {
    target: typeId ? { entityTypeId: typeId } : null,
  } as unknown as TrashTypeRecoveryPreview,
})

test('going back to a type picked before waits for its fresh read before Restore can use it', () => {
  const firstA = answer(1, 'a')
  assert.equal(previewFor(firstA, 'wren', 1).current, firstA.preview)

  // B picked (round 2) and A again (round 3) before B answers: the first A answer shows, without its target.
  const back = previewFor(firstA, 'wren', 3)
  assert.equal(back.current, null)
  assert.equal(back.preview?.target, null)

  const freshA = answer(3, 'a')
  assert.equal(previewFor(freshA, 'wren', 3).current, freshA.preview)
  // Another entry, or the same one reopened (a new round), never reuses it.
  assert.equal(previewFor(freshA, 'skiff', 3).preview, null)
  assert.equal(previewFor(freshA, 'wren', 4).current, null)
})

test('a failed read keeps the last answer on screen and a retry of the same pick makes it current', () => {
  const before = answer(1, null)
  // The read of round 2 failed: the shown answer stays, so the type and mode controls stay, with no target.
  const failed = previewFor(before, 'wren', 2)
  assert.notEqual(failed.preview, null)
  assert.equal(failed.current, null)

  const retried = answer(2, 'b')
  assert.equal(previewFor(retried, 'wren', 2).current, retried.preview)
  // A first read that failed has nothing to show: the drawer offers only the retry.
  assert.equal(previewFor(null, 'wren', 1).preview, null)
})

test('a link the API refuses is left out of the choices, listed as incompatible and Restore waits', () => {
  const link = 6
  const dock = source('dock', link)
  const berth = target('berth', link)
  const refused = [{ fromFieldId: 'dock', toFieldId: 'berth' }]
  assert.deepEqual(
    choicesFor(dock, [berth], []).map((field) => field.id),
    ['berth'],
  )
  assert.deepEqual(choicesFor(dock, [berth], refused), [])

  const state = mappingState([dock], [berth], {}, refused)
  assert.deepEqual(
    state.incompatible.map((field) => field.id),
    ['dock'],
  )
  assert.equal(state.canRestore, false)
  assert.equal(mappingState([dock], [berth], { dock: null }, refused).canRestore, true)
})
