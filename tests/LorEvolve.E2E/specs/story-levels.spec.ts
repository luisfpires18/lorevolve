import { expect, test, type Page } from '@playwright/test'
import { acceptConfirm } from './support/confirm'
import { saveLevels } from './support/levels'
import { person, Role, share } from './support/people'
import { post, signUp, unique } from './support/trash'

/**
 * Issue #656 (C2 of #599, plan PR #654): a Writing story with a custom level after Beat shows "Add Speech" on each
 * beat of a scene card; the nodes are the project outline's rows, scoped to their beat, edited in the node drawer with a
 * line saying where they sit. A reader sees them without tools; the Structure view picks up a level added on Levels; a
 * beat that holds a node cannot be dropped from its scene.
 */

type Tree = {
  children: Record<string, string[]>
  nodes: {
    id: string
    parentId: string | null
    beatId: string | null
    title: string | null
    sortOrder: number
  }[]
}
type Levels = {
  levels: { id: string; key: string; label: string | null; isOptional: boolean }[]
  version: string
}

const world = (page: Page) =>
  post(page, '/api/universes', { name: unique('Nodeworld '), description: null, accentColor: null })

const story = (page: Page, universeId: string) =>
  post(page, `/api/universes/${universeId}/stories`, {
    title: unique('Node story '),
    premise: null,
    status: 1,
  })

/** Adds custom levels after Beat through the levels API, as the Levels view saves them. */
async function addLevels(page: Page, storyId: string, labels: string[]) {
  const current = (await (
    await page.request.get(`/api/projects/${storyId}/levels`)
  ).json()) as Levels
  const response = await page.request.put(`/api/projects/${storyId}/levels`, {
    data: {
      expectedVersion: current.version,
      levels: [
        ...current.levels.map((level) => ({
          id: level.id,
          key: level.key,
          label: level.label ?? '',
          isOptional: level.isOptional,
        })),
        ...labels.map((label) => ({ key: label.toLowerCase(), label, isOptional: false })),
      ],
    },
  })
  expect(response.ok(), await response.text()).toBe(true)
}

/** A scene with the given beats; answers the scene id and its beat ids in order. */
async function scene(
  page: Page,
  universeId: string,
  storyId: string,
  title: string,
  beats: string[],
) {
  const base = `/api/universes/${universeId}/stories/${storyId}/scenes`
  const id = await post(page, base, {
    title,
    summary: null,
    notes: null,
    povEntityId: null,
    chronology: null,
    entityIds: [],
    chapterId: null,
  })
  const read = (await (await page.request.get(`${base}/${id}`)).json()) as { version: number }
  const saved = await page.request.put(`${base}/${id}`, {
    data: {
      title,
      summary: null,
      notes: null,
      povEntityId: null,
      chronology: null,
      entityIds: [],
      chapterId: null,
      expectedVersion: read.version,
      beats: beats.map((beat) => ({ title: beat, note: null })),
    },
  })
  expect(saved.ok(), await saved.text()).toBe(true)
  const after = (await saved.json()) as { beats: { id: string }[] }
  return { id, beats: after.beats.map((beat) => beat.id) }
}

const node = (
  page: Page,
  storyId: string,
  level: string,
  title: string,
  at: { parentId?: string; beatId?: string },
) =>
  post(page, `/api/projects/${storyId}/structure`, {
    level,
    title,
    summary: null,
    parentId: at.parentId ?? null,
    beatId: at.parentId ? undefined : at.beatId,
  })

async function treeOf(page: Page, storyId: string) {
  const response = await page.request.get(`/api/projects/${storyId}/structure`)
  expect(response.ok()).toBe(true)
  return (await response.json()) as Tree
}

async function openStructure(page: Page, universeId: string, storyId: string) {
  await page.goto(`/app/universes/${universeId}/projects/${storyId}/structure`)
  await expect(page.getByTestId('story-page')).toBeVisible()
}

/** Unfolds the (one) scene on the page, then its beats: both start folded. */
async function openBeats(page: Page) {
  await page.getByTestId('scene-toggle').click()
  await page.getByTestId('scene-beats-toggle').click()
  await expect(page.getByTestId('scene-beats')).toBeVisible()
}

test('a default story reads as before: New arc, New chapter, New scene, and no Add button on a beat', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await scene(page, universeId, storyId, 'The Gate', ['Arrival'])

  await openStructure(page, universeId, storyId)
  await expect(page.getByTestId('new-arc')).toBeVisible()
  await expect(page.getByTestId('new-chapter')).toBeVisible()
  await expect(page.getByTestId('new-scene')).toBeVisible()
  await openBeats(page)
  await expect(page.getByTestId('scene-beat')).toHaveCount(1)
  await expect(page.locator('[data-testid^="story-beat-add-"]')).toHaveCount(0)
})

test('Add Speech on a beat makes a node on that beat, edited in the drawer, its status kept across a reload, then deleted', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await addLevels(page, storyId, ['Speech'])
  const { beats } = await scene(page, universeId, storyId, 'The Gate', ['Arrival'])
  const beat = beats[0]!

  await openStructure(page, universeId, storyId)
  await openBeats(page)
  const add = page.getByTestId(`story-beat-add-speech-${beat}`)
  await expect(add).toHaveText('Add Speech')
  await add.click()

  const editor = page.getByTestId('project-node-editor')
  await expect(editor).toBeVisible()
  await expect(editor.getByTestId('project-node-where')).toHaveText('In The Gate, Arrival')
  await editor.getByTestId('project-node-title').fill('Opening words')
  await editor.getByTestId('project-node-canon-canon').click()
  await editor.getByTestId('project-node-save').click()
  await expect(editor).toBeHidden()

  const created = (await treeOf(page, storyId)).nodes
  expect(created).toHaveLength(1)
  const id = created[0]!.id
  expect(created[0]!.beatId).toBe(beat)
  await expect(page.getByTestId(`project-node-${id}`)).toContainText('Opening words')
  await expect(page.getByTestId(`project-node-canon-${id}`)).toHaveText('Canon')

  await page.reload()
  await openBeats(page)
  await expect(page.getByTestId(`project-node-${id}`)).toContainText('Opening words')
  await expect(page.getByTestId(`project-node-canon-${id}`)).toHaveText('Canon')

  await page.getByTestId(`project-node-actions-${id}`).click()
  await page.getByTestId(`project-node-delete-${id}`).click()
  await acceptConfirm(page)
  await expect(page.getByTestId(`project-node-${id}`)).toHaveCount(0)
  expect((await treeOf(page, storyId)).nodes).toHaveLength(0)
})

test('nodes reorder and nest inside their own beat; another beat is never touched or offered', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await addLevels(page, storyId, ['Speech', 'Line'])
  const { beats } = await scene(page, universeId, storyId, 'The Gate', ['Arrival', 'Departure'])
  const [first, second] = [beats[0]!, beats[1]!]
  const one = await node(page, storyId, 'speech', 'One', { beatId: first })
  const two = await node(page, storyId, 'speech', 'Two', { beatId: first })
  const other = await node(page, storyId, 'speech', 'Elsewhere', { beatId: second })
  const line = await node(page, storyId, 'line', 'A line', { parentId: one })

  await openStructure(page, universeId, storyId)
  await openBeats(page)
  const beatRows = page.getByTestId('scene-beat')
  await expect(beatRows.nth(0).getByTestId(`project-node-${one}`)).toBeVisible()
  await expect(beatRows.nth(0).getByTestId(`project-node-${other}`)).toHaveCount(0)
  await expect(beatRows.nth(1).getByTestId(`project-node-${other}`)).toBeVisible()

  // Two moves up among the first beat's nodes only.
  await page.getByTestId(`project-node-actions-${two}`).click()
  await page.getByTestId(`project-node-up-${two}`).click()
  await expect
    .poll(async () => {
      const nodes = (await treeOf(page, storyId)).nodes
      return nodes
        .filter((candidate) => candidate.parentId === null && candidate.beatId === first)
        .sort((a, b) => a.sortOrder - b.sortOrder)
        .map((candidate) => candidate.id)
    })
    .toEqual([two, one])
  const tree = await treeOf(page, storyId)
  expect(tree.nodes.find((candidate) => candidate.id === other)?.beatId).toBe(second)
  expect(tree.nodes.find((candidate) => candidate.id === line)?.beatId).toBe(first)

  // The nested line may move to Two, on its own beat, never to a Speech of another beat.
  await page.getByTestId(`project-node-actions-${line}`).click()
  await expect(page.getByTestId(`project-node-move-${line}-${two}`)).toBeVisible()
  await expect(page.getByTestId(`project-node-move-${line}-${other}`)).toHaveCount(0)
  await page.getByTestId(`project-node-move-${line}-${two}`).click()
  await expect
    .poll(async () =>
      (await treeOf(page, storyId)).nodes.find((candidate) => candidate.id === line),
    )
    .toMatchObject({ parentId: two, beatId: first })
})

test('a reader without edit rights sees the nodes and no tools', async ({ browser }) => {
  const owner = await person(browser, 'nodeowner')
  const reader = await person(browser, 'nodereader')
  const universeId = await world(owner.page)
  const storyId = await story(owner.page, universeId)
  await addLevels(owner.page, storyId, ['Speech'])
  const { beats } = await scene(owner.page, universeId, storyId, 'The Gate', ['Arrival'])
  const id = await node(owner.page, storyId, 'speech', 'Opening words', { beatId: beats[0]! })
  await share(owner.page, universeId, reader, Role.Viewer)

  const page = reader.page
  await openStructure(page, universeId, storyId)
  await openBeats(page)
  await expect(page.getByTestId(`project-node-${id}`)).toContainText('Opening words')
  await expect(page.locator('[data-testid^="story-beat-add-"]')).toHaveCount(0)
  await expect(page.getByTestId(`project-node-open-${id}`)).toHaveCount(0)
  await expect(page.getByTestId(`project-node-actions-${id}`)).toHaveCount(0)
  await expect(page.getByTestId(`project-node-delete-${id}`)).toHaveCount(0)

  await owner.context.close()
  await reader.context.close()
})

test('a level added on Levels shows on Structure without a reload', async ({ page }) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await scene(page, universeId, storyId, 'The Gate', ['Arrival'])

  await openStructure(page, universeId, storyId)
  await openBeats(page)
  await expect(page.locator('[data-testid^="story-beat-add-"]')).toHaveCount(0)

  await page.getByTestId('story-view-levels').click()
  await page.getByTestId('level-add').click()
  await page.getByTestId('level-name-4').fill('Speech')
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-save')).toHaveAttribute('data-state', /saved|clean/)

  await page.getByTestId('story-view-scenes').click()
  await openBeats(page)
  await expect(page.locator('[data-testid^="story-beat-add-"]')).toHaveText('Add Speech')
})

test('a beat that holds a node cannot be taken out of its scene', async ({ page }) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await addLevels(page, storyId, ['Speech'])
  const { id: sceneId, beats } = await scene(page, universeId, storyId, 'The Gate', ['Arrival'])
  const id = await node(page, storyId, 'speech', 'Opening words', { beatId: beats[0]! })

  await openStructure(page, universeId, storyId)
  await page.getByTestId('scene-edit').click()
  await expect(page.getByTestId('scene-form')).toBeVisible()
  await page.getByTestId('scene-beat-remove').click()
  await page.getByTestId('save-scene').click()
  await expect(page.getByTestId('scene-error')).toContainText(
    'A beat you took out still holds items. Move or delete them first, then save.',
  )

  const read = (await (
    await page.request.get(`/api/universes/${universeId}/stories/${storyId}/scenes/${sceneId}`)
  ).json()) as { beats: { id: string }[] }
  expect(read.beats.map((beat) => beat.id)).toEqual(beats)
  expect((await treeOf(page, storyId)).nodes.map((candidate) => candidate.id)).toEqual([id])
})

test('two custom levels swapped on Levels change which one a beat takes', async ({ page }) => {
  await signUp(page)
  const universeId = await world(page)
  const storyId = await story(page, universeId)
  await addLevels(page, storyId, ['Speech', 'Line'])
  const { beats } = await scene(page, universeId, storyId, 'The Gate', ['Arrival'])
  const beat = beats[0]!

  await openStructure(page, universeId, storyId)
  await openBeats(page)
  await expect(page.getByTestId(`story-beat-add-speech-${beat}`)).toHaveText('Add Speech')

  // Arc, Chapter, Scene, Beat, Speech, Line: Line goes above Speech.
  await page.getByTestId('story-view-levels').click()
  await expect(page.getByTestId('level-name-5')).toHaveValue('Line')
  await page.getByTestId('level-up-5').click()
  await saveLevels(page)

  await page.getByTestId('story-view-scenes').click()
  await openBeats(page)
  await expect(page.getByTestId(`story-beat-add-line-${beat}`)).toHaveText('Add Line')
  await expect(page.getByTestId(`story-beat-add-speech-${beat}`)).toHaveCount(0)
})
