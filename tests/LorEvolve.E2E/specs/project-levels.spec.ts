import { expect, test, type Page } from '@playwright/test'
import { addTopLevel, saveLevels } from './support/levels'
import { post, signUp, unique } from './support/trash'

/**
 * Issue #646: a Series, Film or Comic opens a Levels view beside Structure. Rename, add, remove and reorder persist and
 * keep each level's id; a save that would strand content is refused with counts and changes nothing; Restore defaults
 * brings the format's levels back. Issue #647: a Writing story's Levels view keeps Chapter, Scene and Beat, takes custom
 * levels after Beat, and lets an empty Arc go (plan PR #644).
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

type Tree = { roots: string[]; children: Record<string, string[]> }

async function story(page: Page, universeId: string) {
  return post(page, `/api/universes/${universeId}/stories`, {
    title: unique('Levels story '),
    premise: null,
    status: 1,
  })
}

async function treeOf(page: Page, storyId: string) {
  const response = await page.request.get(`/api/projects/${storyId}/structure`)
  expect(response.ok()).toBe(true)
  return (await response.json()) as Tree
}

test('a story starts with Arc, Chapter, Scene and Beat, takes Speech after Beat, and loses an empty Arc', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)

  await open(page, universeId, storyId)
  // A story keeps its own bar of views (StoryBar), not the project tabs.
  await expect(page.getByTestId('story-view-levels')).toHaveAttribute('aria-current', 'page')
  for (const [index, name] of ['Arc', 'Chapter', 'Scene', 'Beat'].entries())
    await expect(page.getByTestId(`level-name-${index}`)).toHaveValue(name)
  // Arc may go; Chapter, Scene and Beat may not, and no built-in changes whether it can be skipped.
  await expect(page.getByTestId('level-remove-0')).toBeVisible()
  for (const index of [1, 2, 3]) {
    await expect(page.getByTestId(`level-remove-${index}`)).toHaveCount(0)
    await expect(page.getByTestId(`level-skippable-${index}`)).toBeDisabled()
  }
  await expect(page.getByTestId('level-skippable-0')).toBeDisabled()

  await page.getByTestId('level-add').click()
  await page.getByTestId('level-name-4').fill('Speech')
  await expect(page.getByTestId('level-remove-4')).toBeVisible()
  await expect(page.getByTestId('level-skippable-4')).toBeEnabled()
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-save')).toHaveAttribute('data-state', /saved|clean/)

  await page.reload()
  await expect(page.getByTestId('level-name-4')).toHaveValue('Speech')
  expect((await levelsOf(page, storyId)).levels.map((level) => level.key)).toEqual([
    'arc',
    'chapter',
    'scene',
    'beat',
    'speech',
  ])
  expect((await treeOf(page, storyId)).children.beat).toContain('speech')

  await page.getByTestId('level-remove-0').click()
  await expect(page.getByTestId('levels-changes')).toContainText('Removed: Arc')
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-save')).toHaveAttribute('data-state', /saved|clean/)

  await page.reload()
  await expect(page.getByTestId('level-name-0')).toHaveValue('Chapter')
  const tree = await treeOf(page, storyId)
  expect(tree.roots[0]).toBe('chapter')
  expect(tree.roots).not.toContain('arc')
})

test('a story with an arc keeps its Arc level: the counts show and nothing changes', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await post(page, `/api/universes/${universeId}/stories/${storyId}/plot-arcs`, {
    title: 'Rise',
    description: null,
    notes: null,
  })
  const before = await levelsOf(page, storyId)

  await open(page, universeId, storyId)
  await page.getByTestId('level-remove-0').click()
  await page.getByTestId('levels-save').click()

  await expect(page.getByTestId('levels-conflict-arc')).toContainText(/Arc: 1 item/)
  await expect(page.getByTestId('levels-conflict')).toContainText('Nothing was saved')
  await page.getByTestId('levels-discard').click()
  await expect(page.getByTestId('level-name-0')).toHaveValue('Arc')
  expect(await levelsOf(page, storyId)).toEqual(before)
})

test('a renamed film level reaches the outline heading, the Add button and the drawer title', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const film = await newProject(page, universeId, FILM, 'feature-film')
  const before = await levelsOf(page, film)
  const saved = await page.request.put(`/api/projects/${film}/levels`, {
    data: {
      expectedVersion: before.version,
      levels: before.levels.map((level) => ({
        id: level.id,
        key: level.key,
        label: level.key === 'act' ? 'Movement' : level.label,
        isOptional: level.isOptional,
      })),
    },
  })
  expect(saved.ok()).toBe(true)

  await page.goto(`/app/universes/${universeId}/projects/${film}/structure`)
  const outline = page.getByTestId('project-outline')
  await expect(outline.getByTestId('project-node-add-act')).toHaveText('Add Movement')

  await outline.getByTestId('project-node-add-act').click()
  const drawer = page.getByTestId('project-node-editor')
  await expect(drawer).toContainText('Movement')
  await page.getByTestId('project-node-save').click()

  const row = outline.getByTestId('project-outline-list-root').locator(':scope > li').first()
  await expect(row).toContainText('Movement')
  await expect(row.getByTestId(/project-node-add-sequence-/)).toBeVisible()
  // A level with no label keeps today's word.
  await expect(row.getByTestId(/project-node-add-scene-/)).toHaveText('Add scene')
})

test('a film level added and moved to the top nests the outline under it, and another film keeps its defaults', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const film = await newProject(page, universeId, FILM, 'feature-film')
  const other = await newProject(page, universeId, FILM, 'feature-film')
  const untouched = await levelsOf(page, other)

  await open(page, universeId, film)
  await addTopLevel(page, 'Prologue')
  await saveLevels(page)

  await page.goto(`/app/universes/${universeId}/projects/${film}/structure`)
  const outline = page.getByTestId('project-outline')
  await expect(outline.getByTestId('project-node-add-prologue')).toHaveText('Add Prologue')
  await expect(outline.getByTestId('project-node-add-act')).toHaveCount(0)
  await outline.getByTestId('project-node-add-prologue').click()
  await page.getByTestId('project-node-save').click()
  await expect(page.getByTestId('project-node-editor')).toHaveCount(0)
  const row = outline.getByTestId('project-outline-list-root').locator(':scope > li').first()
  await expect(row.getByTestId(/project-node-add-act-/)).toBeVisible()

  await page.goto(`/app/universes/${universeId}/projects/${other}/structure`)
  await expect(outline.getByTestId('project-node-add-act')).toBeVisible()
  await expect(outline.getByTestId(/project-node-add-prologue/)).toHaveCount(0)
  expect(await levelsOf(page, other)).toEqual(untouched)
})

test('a renamed and a reordered comic level reach the Add button, the drawer title and the outline heading', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const comic = await newProject(page, universeId, COMIC, 'western-comic')

  await open(page, universeId, comic)
  await page.getByTestId('level-name-0').fill('Number')
  await addTopLevel(page, 'Prologue')
  await saveLevels(page)

  await page.goto(`/app/universes/${universeId}/projects/${comic}/structure`)
  const outline = page.getByTestId('project-outline')
  const drawer = page.getByTestId('project-node-editor')
  await expect(outline.getByTestId('project-node-add-prologue')).toHaveText('Add Prologue')
  await expect(outline.getByTestId('project-node-add-issue')).toHaveCount(0)
  await outline.getByTestId('project-node-add-prologue').click()
  await page.getByTestId('project-node-save').click()
  await expect(drawer).toHaveCount(0)

  const prologue = outline.getByTestId('project-outline-list-root').locator(':scope > li').first()
  const add = prologue.getByTestId(/project-node-add-issue-/)
  await expect(add).toHaveText('Add Number')
  await add.click()
  await expect(drawer).toContainText('Number')
  await page.getByTestId('project-node-save').click()
  await expect(drawer).toHaveCount(0)
  await expect(prologue.getByRole('listitem').first()).toContainText('Number')
})

test('a comic level that holds content cannot be removed, and Discard leaves everything as it was', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const comic = await newProject(page, universeId, COMIC, 'western-comic')
  const issue = await post(page, `/api/projects/${comic}/structure`, {
    level: 'issue',
    title: 'One',
    parentId: null,
    summary: null,
  })
  await post(page, `/api/projects/${comic}/structure`, {
    level: 'page',
    title: null,
    parentId: issue,
    summary: null,
  })
  const before = await levelsOf(page, comic)
  const nodes = await nodeCount(page, comic)

  await open(page, universeId, comic)
  await page.getByTestId('level-remove-1').click()
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-conflict-page')).toContainText(/Page: \d+ items?/)
  await expect(page.getByTestId('levels-conflict')).toContainText('Nothing was saved')

  await page.getByTestId('levels-discard').click()
  await expect(page.getByTestId('levels-conflict')).toHaveCount(0)
  await expect(page.getByTestId('level-name-1')).toHaveValue('Page')
  expect(await levelsOf(page, comic)).toEqual(before)
  expect(await nodeCount(page, comic)).toBe(nodes)
})
