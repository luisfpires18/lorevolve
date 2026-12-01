import { expect, test, type Page } from '@playwright/test'
import { post, signUp, unique } from './support/trash'

/**
 * Issue #646: a Series, Film or Comic opens a Levels view beside Structure. Rename, add, remove and reorder persist and
 * keep each level's id; a save that would strand content is refused with counts and changes nothing; Restore defaults
 * brings the format's levels back. The Writing story's Levels view is #647's spec (plan PR #644).
 */

type Level = { id: string; key: string; label: string | null; isOptional: boolean; order: number }
type Levels = { levels: Level[]; version: string; isDefault: boolean }

async function world(page: Page) {
  return post(page, '/api/universes', { name: unique('Levelworld '), description: null })
}

async function newProject(page: Page, universeId: string, kind: number, format: string) {
  return post(page, '/api/projects', {
    name: unique('Levels '),
    kind,
    lifecycle: 0,
    subtype: null,
    summary: null,
    universeId,
    expectedVersion: null,
    format,
  })
}

const FILM = 3
const COMIC = 4

async function levelsOf(page: Page, projectId: string) {
  const response = await page.request.get(`/api/projects/${projectId}/levels`)
  expect(response.ok()).toBe(true)
  return (await response.json()) as Levels
}

async function nodeCount(page: Page, projectId: string) {
  const response = await page.request.get(`/api/projects/${projectId}/structure`)
  expect(response.ok()).toBe(true)
  return ((await response.json()) as { nodes: unknown[] }).nodes.length
}

const open = (page: Page, universeId: string, projectId: string) =>
  page.goto(`/app/universes/${universeId}/projects/${projectId}/levels`)

test('a film level that holds content cannot be removed, and Discard leaves everything as it was', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const film = await newProject(page, universeId, FILM, 'feature-film')
  const act = await post(page, `/api/projects/${film}/structure`, {
    level: 'act',
    title: 'One',
    parentId: null,
    summary: null,
  })
  const sequence = await post(page, `/api/projects/${film}/structure`, {
    level: 'sequence',
    title: 'Chase',
    parentId: act,
    summary: null,
  })
  await post(page, `/api/projects/${film}/structure`, {
    level: 'scene',
    title: 'Roofs',
    parentId: sequence,
    summary: null,
  })
  const before = await levelsOf(page, film)
  const nodes = await nodeCount(page, film)

  await open(page, universeId, film)
  await expect(page.getByTestId('projecttab-levels')).toHaveAttribute('aria-current', 'page')
  // Act, Sequence, Scene, Beat: remove Sequence.
  await page.getByTestId('level-remove-1').click()
  await expect(page.getByTestId('levels-changes')).toContainText('Removed: Sequence')
  await page.getByTestId('levels-save').click()

  await expect(page.getByTestId('levels-conflict')).toContainText(
    'Content still sits in these levels',
  )
  await expect(page.getByTestId('levels-conflict-sequence')).toContainText(/Sequence: \d+ items?/)
  await expect(page.getByTestId('levels-conflict')).toContainText('Nothing was saved')
  // The draft is kept, the server changed nothing.
  await expect(page.getByTestId('level-row-0')).toBeVisible()
  expect((await levelsOf(page, film)).version).toBe(before.version)

  await page.getByTestId('levels-discard').click()
  await expect(page.getByTestId('levels-conflict')).toHaveCount(0)
  await expect(page.getByTestId('level-name-1')).toHaveValue('Sequence')
  expect(await levelsOf(page, film)).toEqual(before)
  expect(await nodeCount(page, film)).toBe(nodes)
})

test('a comic keeps a renamed level across a reload, its id stays, another comic is untouched, and Restore defaults undoes it', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const comic = await newProject(page, universeId, COMIC, 'western-comic')
  const other = await newProject(page, universeId, COMIC, 'western-comic')
  const before = await levelsOf(page, comic)
  const pageLevel = before.levels.find((level) => level.key === 'page')!

  await open(page, universeId, comic)
  await expect(page.getByTestId('level-name-1')).toHaveValue('Page')
  await page.getByTestId('level-name-1').fill('Spread')
  await expect(page.getByTestId('levels-changes')).toContainText('Page is now Spread')
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-save')).toHaveAttribute('data-state', /saved|clean/)

  await page.reload()
  await expect(page.getByTestId('level-name-1')).toHaveValue('Spread')
  const after = await levelsOf(page, comic)
  expect(after.levels.find((level) => level.key === 'page')).toMatchObject({
    id: pageLevel.id,
    label: 'Spread',
  })
  // Another project of the same format is unaffected.
  const untouched = await levelsOf(page, other)
  expect(untouched.isDefault).toBe(true)
  expect(untouched.levels.map((level) => level.label)).toEqual([null, null, null])

  await page.getByTestId('levels-restore').click()
  await page.getByTestId('confirm-dialog-confirm').click()
  await expect(page.getByTestId('level-name-1')).toHaveValue('Page')
  expect((await levelsOf(page, comic)).isDefault).toBe(true)
})

test('the levels page fits a phone and Save stays reachable', async ({ page }) => {
  await signUp(page)
  const universeId = await world(page)
  const comic = await newProject(page, universeId, COMIC, 'western-comic')
  await page.setViewportSize({ width: 375, height: 740 })
  await open(page, universeId, comic)

  await page.getByTestId('level-add').click()
  await page.getByTestId('level-name-3').fill('A level with a rather long name to wrap')
  await expect(page.getByTestId('levels-save')).toBeVisible()
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )
  expect(overflow).toBeLessThanOrEqual(0)
  await page.getByTestId('levels-save').scrollIntoViewIfNeeded()
  await expect(page.getByTestId('levels-save')).toBeInViewport()
})
