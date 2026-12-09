import { expect, test, type Page } from '@playwright/test'

/**
 * Issue #294: Comic hierarchies. Each format's outline offers its own root level, pages hold panels, and the outline
 * survives a reload.
 */

const PASSWORD = 'Test-password-123!'

const FORMATS = [
  { format: 'western-comic', root: 'issue' },
  { format: 'manga', root: 'chapter' },
  { format: 'one-shot', root: 'page' },
  { format: 'webcomic', root: 'episode' },
]

function unique(prefix: string) {
  return `${prefix}${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`
}

async function signUp(page: Page) {
  const username = unique('comicst')
  await page.goto('/register')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Email').fill(`${username}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD)
  await page.getByLabel('Confirm password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.waitForURL('/app')
}

async function saveEditor(page: Page, title: string) {
  const editor = page.getByTestId('project-node-editor')
  await expect(editor).toBeVisible()
  await editor.getByTestId('project-node-title').fill(title)
  await editor.getByTestId('project-node-save').click()
  await expect(editor).toBeHidden()
}

async function newComic(page: Page, format: string | null) {
  const world = (await (
    await page.request.post('/api/universes', {
      data: { name: unique('Comicworld '), description: null },
    })
  ).json()) as { id: string }
  const created = await page.request.post('/api/projects', {
    data: {
      name: unique('Comic '),
      kind: 4,
      lifecycle: 0,
      subtype: null,
      summary: null,
      universeId: world.id,
      expectedVersion: null,
      format,
    },
  })
  expect(created.ok()).toBe(true)
  return { worldId: world.id, id: ((await created.json()) as { id: string }).id }
}

/** Adds a node through its Add button and returns the new row's id. */
async function addNode(page: Page, addTestId: string, title: string) {
  const outline = page.getByTestId('project-outline')
  await outline.getByTestId(addTestId).click()
  await saveEditor(page, title)
  const row = outline.locator('li', { hasText: title }).last()
  await expect(row).toBeVisible()
  return ((await row.getAttribute('data-testid')) ?? '').replace('project-node-', '')
}

for (const { format, root } of FORMATS) {
  test(`a ${format} outline adds ${root}, page and panel and keeps them after a reload`, async ({
    page,
  }) => {
    await signUp(page)
    const { worldId, id } = await newComic(page, format)

    await page.goto(`/app/universes/${worldId}/projects/${id}/structure`)
    const outline = page.getByTestId('project-outline')
    await expect(outline).toBeVisible()
    await expect(outline.getByTestId(`project-node-add-${root}`)).toBeVisible()

    await outline.getByTestId(`project-node-add-${root}`).click()
    await saveEditor(page, 'First')
    const rows = outline.getByTestId('project-outline-list-root').locator(':scope > li')
    await expect(rows).toHaveCount(1)
    const rootId = ((await rows.first().getAttribute('data-testid')) ?? '').replace(
      'project-node-',
      '',
    )

    let pageId = rootId
    if (root !== 'page') {
      await outline.getByTestId(`project-node-add-page-${rootId}`).click()
      await saveEditor(page, 'Page One')
      pageId = (
        (await outline.locator('li', { hasText: 'Page One' }).last().getAttribute('data-testid')) ??
        ''
      ).replace('project-node-', '')
    }
    await outline.getByTestId(`project-node-add-panel-${pageId}`).click()
    await saveEditor(page, 'Panel One')

    await page.reload()
    await expect(outline.getByText('First')).toBeVisible()
    await expect(outline.getByText('Panel One')).toBeVisible()

    // A Types row each (#456): a top part folds the parts under it, a panel, with nothing under it, has no fold.
    await expect(rows.first().getByTestId(`project-node-${rootId}-toggle`)).toBeVisible()
    const panel = outline.locator('li.types__row', { hasText: 'Panel One' }).last()
    await expect(panel).toBeVisible()
    await expect(panel.locator('[data-testid$="-toggle"]')).toHaveCount(0)
    // The Volumes sit on the same page as the outline.
    await expect(page.getByTestId('comic-collections-volume')).toBeVisible()
  })
}

test('a Comic takes a custom level and status, and a second Comic keeps its defaults', async ({
  page,
}) => {
  await signUp(page)
  const outline = page.getByTestId('project-outline')

  // Without a format: the outline, and the way to its levels.
  const plain = await newComic(page, null)
  await page.goto(`/app/universes/${plain.worldId}/projects/${plain.id}/structure`)
  await expect(outline.getByTestId('project-node-add-chapter')).toBeVisible()
  await page.getByTestId('projecttab-levels').click()
  await expect(page).toHaveURL(/\/levels$/)
  await expect(page.getByTestId('projecttab-levels')).toHaveAttribute('aria-current', 'page')

  // A custom level between Issue and Page, saved through the API so its key is known.
  const comic = await newComic(page, 'western-comic')
  const before = (await (await page.request.get(`/api/projects/${comic.id}/levels`)).json()) as {
    version: string | null
    levels: { id: string | null; key: string; label: string; isOptional: boolean }[]
  }
  const levels = before.levels.map(({ id, key, label, isOptional }) => ({
    id,
    key,
    label,
    isOptional,
  }))
  levels.splice(1, 0, { id: null, key: 'spread', label: 'Spread', isOptional: true })
  const saved = await page.request.put(`/api/projects/${comic.id}/levels`, {
    data: { expectedVersion: before.version, levels },
  })
  expect(saved.ok()).toBe(true)

  await page.goto(`/app/universes/${comic.worldId}/projects/${comic.id}/structure`)
  const issueId = await addNode(page, 'project-node-add-issue', 'Issue One')
  const spreadId = await addNode(page, `project-node-add-spread-${issueId}`, 'Spread One')
  const pageId = await addNode(page, `project-node-add-page-${issueId}`, 'Page One')

  for (const nodeId of [pageId, spreadId]) {
    await outline
      .getByTestId(`project-node-${nodeId}`)
      .getByRole('button', { name: 'Edit' })
      .first()
      .click()
    const editor = page.getByTestId('project-node-editor')
    await editor.getByTestId('project-node-canon-canon').click()
    await editor.getByTestId('project-node-save').click()
    await expect(editor).toBeHidden()
  }

  await page.reload()
  await expect(outline.getByTestId(`project-node-canon-${pageId}`)).toHaveText('Canon')
  await expect(outline.getByTestId(`project-node-canon-${spreadId}`)).toHaveText('Canon')
  await expect(outline.getByTestId(`project-node-canon-${issueId}`)).toHaveText('Draft')

  const second = await newComic(page, 'western-comic')
  await page.goto(`/app/universes/${second.worldId}/projects/${second.id}/structure`)
  const secondIssue = await addNode(page, 'project-node-add-issue', 'Other Issue')
  await expect(outline.getByTestId(`project-node-add-page-${secondIssue}`)).toBeVisible()
  await expect(outline.locator('[data-testid^="project-node-add-spread-"]')).toHaveCount(0)
})
