import { expect, test, type Page } from '@playwright/test'
import { addTopLevel, saveLevels } from './support/levels'
import { post, signUp, unique } from './support/trash'

/**
 * Issue #671: a Series' own level shows in the Cinema workspace where the order puts it, holds its own status, and
 * stays with that Series. The shared outline is all there is: no seasons are asked for.
 */

type Levels = {
  version: number
  levels: { id: string; key: string; label: string | null; isOptional: boolean }[]
}

const series = (page: Page, universeId: string) =>
  post(page, '/api/projects', {
    name: unique('Levels '),
    kind: 2,
    lifecycle: 0,
    subtype: null,
    summary: null,
    universeId,
    expectedVersion: null,
    format: 'tv-show',
  })

async function levelsOf(page: Page, projectId: string) {
  const response = await page.request.get(`/api/projects/${projectId}/levels`)
  expect(response.ok()).toBe(true)
  return (await response.json()) as Levels
}

test('a series level added after Episode sits under episodes, keeps its status and is its own', async ({
  page,
}) => {
  const seasons: string[] = []
  page.on('request', (request) => {
    if (/\/api\/.*\/seasons/.test(request.url())) seasons.push(request.url())
  })
  await signUp(page)
  const universeId = await post(page, '/api/universes', {
    name: unique('Levelworld '),
    description: null,
  })
  const first = await series(page, universeId)
  const second = await series(page, universeId)
  const untouched = await levelsOf(page, second)

  const before = await levelsOf(page, first)
  const rows: { id?: string; key?: string; label: string | null; isOptional: boolean }[] = [
    ...before.levels,
  ]
  const after = rows.findIndex((level) => level.key === 'episode') + 1
  rows.splice(after, 0, { key: 'interlude', label: 'Interlude', isOptional: true })
  const saved = await page.request.put(`/api/projects/${first}/levels`, {
    data: { expectedVersion: before.version, levels: rows },
  })
  expect(saved.ok()).toBe(true)
  const key = 'interlude'

  const node = (level: string, parentId: string | null) =>
    post(page, `/api/projects/${first}/structure`, { level, parentId, title: null, summary: null })
  const season = await node('season', null)
  const episode = await node('episode', season)

  await page.goto(`/app/universes/${universeId}/projects/${first}/structure`)
  const outline = page.getByTestId('project-outline')
  const add = outline.getByTestId(`project-node-add-${key}-${episode}`)
  await expect(add).toHaveText('Add Interlude')
  await expect(outline.getByTestId(`project-node-add-${key}-${season}`)).toHaveCount(0)

  await add.click()
  const drawer = page.getByTestId('project-node-editor')
  await drawer.getByTestId('project-node-canon-canon').click()
  await page.getByTestId('project-node-save').click()
  await expect(drawer).toHaveCount(0)

  await page.reload()
  const row = outline.getByRole('listitem').filter({ hasText: 'Untitled Interlude' }).last()
  await expect(row).toContainText('Canon')
  await expect(page.getByTestId('project-outline-earlier')).toHaveCount(0)
  expect(await levelsOf(page, second)).toEqual(untouched)
  expect(seasons).toEqual([])
})

test('a renamed and a reordered series level reach the outline, keep a status and stay with that series', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await post(page, '/api/universes', {
    name: unique('Levelworld '),
    description: null,
  })
  const first = await series(page, universeId)
  const second = await series(page, universeId)
  const untouched = await levelsOf(page, second)

  await page.goto(`/app/universes/${universeId}/projects/${first}/levels`)
  await page.getByTestId('level-name-0').fill('Cycle')
  await addTopLevel(page, 'Prologue')
  await saveLevels(page)

  await page.goto(`/app/universes/${universeId}/projects/${first}/structure`)
  const outline = page.getByTestId('project-outline')
  const drawer = page.getByTestId('project-node-editor')
  await expect(outline.getByTestId('project-node-add-prologue')).toHaveText('Add Prologue')
  await expect(outline.getByTestId('project-node-add-season')).toHaveCount(0)
  await outline.getByTestId('project-node-add-prologue').click()
  await page.getByTestId('project-node-save').click()
  await expect(drawer).toHaveCount(0)

  const prologue = outline.getByTestId('project-outline-list-root').locator(':scope > li').first()
  const add = prologue.getByTestId(/project-node-add-season-/)
  await expect(add).toHaveText('Add Cycle')
  await add.click()
  await expect(drawer).toContainText('Cycle')
  await drawer.getByTestId('project-node-canon-canon').click()
  await page.getByTestId('project-node-save').click()
  await expect(drawer).toHaveCount(0)

  await page.reload()
  const cycle = prologue.getByRole('listitem').first()
  await expect(cycle).toContainText('Cycle')
  await expect(cycle).toContainText('Canon')

  await page.goto(`/app/universes/${universeId}/projects/${second}/structure`)
  await expect(outline.getByTestId('project-node-add-season')).toBeVisible()
  await expect(outline.getByTestId('project-node-add-season')).not.toContainText('Cycle')
  expect(await levelsOf(page, second)).toEqual(untouched)
})

test('a series level that holds content cannot be removed, and Discard leaves everything as it was', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await post(page, '/api/universes', {
    name: unique('Levelworld '),
    description: null,
  })
  const show = await series(page, universeId)
  const node = (level: string, parentId: string | null) =>
    post(page, `/api/projects/${show}/structure`, { level, parentId, title: null, summary: null })
  await node('episode', await node('season', null))
  const before = await levelsOf(page, show)

  await page.goto(`/app/universes/${universeId}/projects/${show}/levels`)
  await page.getByTestId('level-remove-1').click()
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-conflict-episode')).toContainText(/Episode: \d+ items?/)
  await expect(page.getByTestId('levels-conflict')).toContainText('Nothing was saved')

  await page.getByTestId('levels-discard').click()
  await expect(page.getByTestId('levels-conflict')).toHaveCount(0)
  await expect(page.getByTestId('level-name-1')).toHaveValue('Episode')
  expect(await levelsOf(page, show)).toEqual(before)
})
