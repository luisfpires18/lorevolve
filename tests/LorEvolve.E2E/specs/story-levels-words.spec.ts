import { expect, test, type Page } from '@playwright/test'
import { post, signUp, unique } from './support/trash'

/**
 * Issue #657 (C3 of #599, plan PR #654): a Writing story says its levels with the author's words - headings, Add
 * buttons, counts and drawer titles - and a story whose Arc level was removed shows Chapters as the root list with no
 * Arc control anywhere. A level with no label keeps today's words.
 */

type Levels = {
  levels: { id: string; key: string; label: string | null; isOptional: boolean }[]
  version: string
}

async function setup(page: Page) {
  const universeId = await post(page, '/api/universes', {
    name: unique('Wordworld '),
    description: null,
    accentColor: null,
  })
  const storyId = await post(page, `/api/universes/${universeId}/stories`, {
    title: unique('Word story '),
    premise: null,
    status: 1,
  })
  const chapter = await post(page, `/api/universes/${universeId}/stories/${storyId}/chapters`, {
    title: 'Ashes',
    summary: null,
    notes: null,
  })
  return { universeId, storyId, chapter }
}

/** Saves the story's levels as the Levels view does: `labels` renames by key, `drop` removes a level. */
async function saveLevels(
  page: Page,
  storyId: string,
  labels: Record<string, string>,
  drop: string[] = [],
) {
  const current = (await (
    await page.request.get(`/api/projects/${storyId}/levels`)
  ).json()) as Levels
  const response = await page.request.put(`/api/projects/${storyId}/levels`, {
    data: {
      expectedVersion: current.version,
      levels: current.levels
        .filter((level) => !drop.includes(level.key))
        .map((level) => ({
          id: level.id,
          key: level.key,
          label: labels[level.key] ?? level.label ?? '',
          isOptional: level.isOptional,
        })),
    },
  })
  expect(response.ok(), await response.text()).toBe(true)
}

async function openStructure(page: Page, universeId: string, storyId: string) {
  await page.goto(`/app/universes/${universeId}/projects/${storyId}/structure`)
  await expect(page.getByTestId('story-page')).toBeVisible()
}

test('renaming Scene and Chapter changes the buttons, counts and the chapter row; a default story is untouched', async ({
  page,
}) => {
  await signUp(page)
  const renamed = await setup(page)
  const plain = await setup(page)
  await saveLevels(page, renamed.storyId, { scene: 'Sequence', chapter: 'Part' })

  await openStructure(page, renamed.universeId, renamed.storyId)
  await expect(page.getByTestId('new-scene')).toHaveText('New Sequence')
  await expect(page.getByTestId('new-chapter')).toHaveText('New Part')
  await expect(page.getByTestId('chapter-new-scene')).toHaveText('Add Sequence')
  await expect(page.getByTestId('story-chapter-count')).toHaveText('Part: 1')
  await page.getByTestId('new-scene').click()
  await expect(page.getByRole('dialog')).toContainText('New Sequence')
  await page.keyboard.press('Escape')

  // A scene's Move to menu and the scene form's chapter choices name the other chapter with the author's word.
  const base = `/api/universes/${renamed.universeId}/stories/${renamed.storyId}`
  await post(page, `${base}/chapters`, { title: 'Embers', summary: null, notes: null })
  await post(page, `${base}/scenes`, {
    title: 'The Gate',
    summary: null,
    notes: null,
    povEntityId: null,
    chronology: null,
    entityIds: [],
    chapterId: renamed.chapter,
  })
  await openStructure(page, renamed.universeId, renamed.storyId)
  await page.getByTestId('scene-actions').click()
  await expect(
    page.getByTestId('scene-move-to-option').filter({ hasText: 'Part 2' }),
  ).toHaveAttribute('data-target', 'Part 2: Embers')
  await page.keyboard.press('Escape')
  await page.getByTestId('scene-edit').click()
  await expect(page.getByTestId('scene-chapter-select')).toContainText('Part 2: Embers')
  await expect(page.getByTestId('scene-chapter-select')).toContainText('No Part')
  await expect(page.getByRole('dialog')).toContainText('Edit Sequence')

  await openStructure(page, plain.universeId, plain.storyId)
  await expect(page.getByTestId('new-scene')).toHaveText('New scene')
  await expect(page.getByTestId('new-chapter')).toHaveText('New chapter')
  await expect(page.getByTestId('chapter-new-scene')).toHaveText('Add scene')
  await expect(page.getByTestId('story-chapter-count')).toHaveText('1 chapter')
  // #658: the Levels view chip says Levels, not Manuscript, and a default scene keeps its edit eyebrow.
  await expect(page.getByTestId('story-view-levels')).toHaveText('Levels')
  await post(page, `/api/universes/${plain.universeId}/stories/${plain.storyId}/scenes`, {
    title: 'The Ford',
    summary: null,
    notes: null,
    povEntityId: null,
    chronology: null,
    entityIds: [],
    chapterId: plain.chapter,
  })
  await openStructure(page, plain.universeId, plain.storyId)
  await page.getByTestId('scene-edit').click()
  await expect(page.getByRole('dialog')).toContainText('Editing a scene')
})

test('an empty story names the renamed Scene in its empty heading, and keeps the default words otherwise', async ({
  page,
}) => {
  await signUp(page)
  const universeId = await post(page, '/api/universes', {
    name: unique('Emptyworld '),
    description: null,
    accentColor: null,
  })
  const storyId = await post(page, `/api/universes/${universeId}/stories`, {
    title: unique('Empty story '),
    premise: null,
    status: 1,
  })
  await openStructure(page, universeId, storyId)
  await expect(page.getByTestId('scenes-empty')).toContainText('No scenes yet.')
  await saveLevels(page, storyId, { scene: 'Sequence' })
  await openStructure(page, universeId, storyId)
  await expect(page.getByTestId('scenes-empty')).toContainText('No Sequence yet.')
})

test('renaming Arc changes the arc row, its Add button and the chapter move and choice labels', async ({
  page,
}) => {
  await signUp(page)
  const s = await setup(page)
  const base = `/api/universes/${s.universeId}/stories/${s.storyId}`
  const arc = await post(page, `${base}/plot-arcs`, {
    title: 'Fall',
    description: null,
    notes: null,
  })
  await post(page, `${base}/chapters`, {
    title: 'Embers',
    summary: null,
    notes: null,
    plotArcId: arc,
  })
  await post(page, `${base}/scenes`, {
    title: 'The Gate',
    summary: null,
    notes: null,
    povEntityId: null,
    chronology: null,
    entityIds: [],
    chapterId: s.chapter,
  })
  await saveLevels(page, s.storyId, { arc: 'Saga' })

  await openStructure(page, s.universeId, s.storyId)
  await expect(page.getByTestId('new-arc')).toHaveText('New Saga')
  await expect(page.getByTestId('arc-new-chapter')).toHaveText('Add chapter')
  await page.getByTestId('chapter-actions').first().click()
  await expect(page.getByTestId('chapter-move-to-arc')).toContainText('Move to Saga 1: Fall')
  await page.keyboard.press('Escape')
  await page.getByTestId('scene-actions').click()
  await expect(
    page.getByTestId('scene-move-to-option').filter({ hasText: 'Embers' }),
  ).toHaveAttribute('data-target', `Saga 1, Chapter 1: Embers`)
  await page.keyboard.press('Escape')
  await page.getByTestId('scene-edit').click()
  await expect(page.getByTestId('scene-chapter-select')).toContainText('Saga 1, Chapter 1')
})

test('Arc controls wait for the levels read: held, New saga never shows; failed, a retry shows instead', async ({
  page,
}) => {
  await signUp(page)
  const s = await setup(page)
  await saveLevels(page, s.storyId, { arc: 'Saga' })
  const route = `**/api/projects/${s.storyId}/structure`
  let release: () => void = () => {}
  const held = new Promise<void>((resolve) => (release = resolve))
  await page.route(route, async (request) => {
    await held
    await request.fallback()
  })
  await page.goto(`/app/universes/${s.universeId}/projects/${s.storyId}/structure`)
  await expect(page.getByTestId('new-chapter')).toBeVisible()
  await expect(page.getByTestId('new-arc')).toHaveCount(0)
  release()
  await expect(page.getByTestId('new-arc')).toHaveText('New Saga')

  await page.unroute(route)
  await page.route(route, (request) => request.abort())
  await openStructure(page, s.universeId, s.storyId)
  await expect(page.getByTestId('story-levels-failed')).toBeVisible()
  await expect(page.getByTestId('chapter')).toHaveCount(1)
  await expect(page.getByTestId('new-arc')).toHaveCount(0)
  await page.unroute(route)
  await page.getByTestId('story-levels-failed').getByRole('button').click()
  await expect(page.getByTestId('new-arc')).toHaveText('New Saga')
})

test('without an Arc level chapters are the root list and no Arc control shows', async ({
  page,
}) => {
  await signUp(page)
  const s = await setup(page)
  await saveLevels(page, s.storyId, {}, ['arc'])

  await openStructure(page, s.universeId, s.storyId)
  await expect(page.getByTestId('chapter')).toHaveCount(1)
  await expect(page.getByTestId('new-arc')).toHaveCount(0)
  await expect(page.getByTestId('arc')).toHaveCount(0)
  await expect(page.getByTestId('story-order-note')).toHaveText(/^Chapters in order/)
  // The item only mounts while the menu is open, so open it first.
  await page.getByTestId('chapter-actions').first().click()
  await expect(page.getByTestId('chapter-move-to-arc')).toHaveCount(0)
  await page.keyboard.press('Escape')

  await page.getByTestId('new-chapter').click()
  await expect(page.getByTestId('chapter-form')).toBeVisible()
  await expect(page.getByTestId('chapter-arc-select')).toHaveCount(0)
})

test('at 390 px in Portuguese the author word reads in the Add button and nothing scrolls sideways', async ({
  page,
}) => {
  // The sign-up form is read in English, so Portuguese is chosen once the account exists.
  await signUp(page)
  await page.addInitScript(() => localStorage.setItem('lorevolve-locale', 'pt-PT'))
  await page.setViewportSize({ width: 390, height: 844 })
  const s = await setup(page)
  await saveLevels(page, s.storyId, { scene: 'Speech', chapter: 'Parte' })

  await openStructure(page, s.universeId, s.storyId)
  await expect(page.getByTestId('new-chapter')).toContainText('Criar Parte')
  await expect(page.getByTestId('chapter-new-scene')).toContainText('Adicionar Speech')
  await page.getByTestId('chapter-new-scene').click()
  await expect(page.getByTestId('save-scene')).toContainText('Adicionar Speech')
  await expect(page.getByTestId('scene-chapter-select')).toContainText('Sem Parte')
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  )
  expect(overflow, `the page scrolls sideways by ${overflow}px`).toBeLessThanOrEqual(1)
})
