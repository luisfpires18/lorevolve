import { expect, test, type Page } from '@playwright/test'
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
