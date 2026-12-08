import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'

const read = (file: string) => readFileSync(new URL(`../src/${file}`, import.meta.url), 'utf8')

test('confirmAction stays a boolean, so a permanent delete is never mistaken for a different answer', () => {
  const source = read('lib/confirm.ts')
  assert.match(
    source,
    /export async function confirmAction\(options: ConfirmOptions\): Promise<boolean>/,
  )
  assert.match(source, /\(await confirmOutcome\(options\)\) !== false/)
})

test('only the story and entry removals tell a move to the Trash from an erase', () => {
  for (const file of ['relationships/relationActions.tsx', 'timeline/timelineActions.tsx']) {
    assert.ok(
      !read(file).includes('confirmOutcome'),
      `${file} treats both answers as the row being gone`,
    )
  }
  assert.ok(read('stories/storyRemovals.tsx').includes('confirmOutcome'))
  // #698: an erased project entry returns to its list, a trashed one goes to the Trash.
  assert.ok(read('lore/useEntryActions.ts').includes('confirmOutcome'))
})
