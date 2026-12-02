import { expect, test, type Page } from '@playwright/test'

/**
 * Issue #145: a project holds seasons, and episodes with their scripts.
 *
 * Since #600 a Film or Series without a format takes the shared outline, so a new one no longer reaches this legacy
 * panel; what stays here is a Comic's volumes and chapters.
 */

const PASSWORD = 'Test-password-123!'

function unique(prefix: string) {
  return `${prefix}${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`
}

async function signUp(page: Page) {
  const username = unique('seasons')
  await page.goto('/register')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Email').fill(`${username}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD)
  await page.getByLabel('Confirm password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.waitForURL('/app')
  return username
}

async function api<T>(page: Page, method: string, path: string, data?: object) {
  const response = await page.request.fetch(path, { method, data })
  expect(response.ok(), `${method} ${path}`).toBe(true)
  return (await response.json()) as T
}

async function universe(page: Page) {
  return api<{ id: string }>(page, 'POST', '/api/universes', {
    name: unique('Seriesworld '),
    description: null,
  })
}

/** Kind and lifecycle travel as numbers: 4 is Comic and 1 is Active. Volumes of chapters, with pages and panels
 * beneath a chapter (#147). */
async function comic(page: Page, universeId: string, subtype: string | null = null) {
  return api<{ id: string }>(page, 'POST', '/api/projects', {
    name: unique('Low Tide '),
    kind: 4,
    lifecycle: 1,
    subtype,
    summary: '',
    universeId,
    expectedVersion: null,
  })
}

test.describe('Project seasons', () => {
  test('a comic says volumes and chapters, and a chapter opens its pages and panels', async ({
    page,
  }) => {
    await signUp(page)
    const world = await universe(page)
    const book = await comic(page, world.id, 'manga')

    await page.goto(`/app/projects/${book.id}/structure`)

    // A comic's own words.
    const panel = page.getByTestId('project-seasons')
    await expect(panel.getByRole('heading', { name: 'Volumes' })).toBeVisible()
    await expect(panel).toContainText('No volumes yet.')

    await page.getByTestId('project-season-add').click()
    await page.getByTestId('project-season-new-name').fill('Volume 1')
    await page.getByTestId('project-season-new-save').click()

    const volume = page.getByTestId('project-season-list').locator('> li').first()
    await volume.getByRole('button', { name: 'Add chapter' }).click()
    await page.getByTestId('project-episode-new-title').fill('The tide goes out')
    await page.getByTestId('project-episode-new-save').click()

    await expect(volume).toContainText('1 chapter')

    // The level only a comic has, folded away until asked for.
    await volume.getByRole('button', { name: 'Open pages' }).click()
    await expect(volume).toContainText('No pages yet.')

    await volume.getByRole('button', { name: 'Add page' }).click()
    await page.locator('[data-testid^="project-page-new-name-"]').first().fill('1')
    await page.locator('[data-testid^="project-page-new-save-"]').first().click()

    const pageRow = volume.locator('[data-testid^="project-page-"]').first()
    await expect(pageRow).toContainText('No panels yet.')

    await pageRow.getByRole('button', { name: 'Add panel' }).click()
    await page.getByTestId('project-panel-new-description').fill('Wide on the saltflats')
    await page.getByTestId('project-panel-new-dialogue').fill('Nobody comes back twice.')
    await page.getByTestId('project-panel-new-save').click()

    await expect(pageRow).toContainText('1 panel')
    await expect(pageRow).toContainText('Wide on the saltflats')
    await expect(pageRow).toContainText('Nothing from the lore')

    // The manga template is the one offered, chosen by the subtype, on Entities, which holds the schema (#196).
    // From the tab bar, the way between a project's views (#271).
    await page.getByTestId('projecttab-entities').click()
    await expect(page.getByTestId('project-schema-offer')).toContainText('Chapter')
  })

  test('a panel is pointed at a lore entry from the screen, and the reference leads to it', async ({
    page,
  }) => {
    await signUp(page)
    const world = await universe(page)
    const book = await comic(page, world.id)

    // A lore entry to point at, and the type it needs.
    const types = await api<{ id: string; name: string }[]>(
      page,
      'GET',
      `/api/universes/${world.id}/entity-types`,
    )
    const entry = await api<{ id: string; name: string }>(
      page,
      'POST',
      `/api/universes/${world.id}/entities`,
      {
        entityTypeId: types[0].id,
        name: 'Alenna Vance',
        summary: null,
        canonStatus: 0,
        aliases: [],
        tags: [],
        fields: [],
      },
    )

    await page.goto(`/app/projects/${book.id}/structure`)

    await page.getByTestId('project-season-add').click()
    await page.getByTestId('project-season-new-name').fill('Volume 1')
    await page.getByTestId('project-season-new-save').click()

    const volume = page.getByTestId('project-season-list').locator('> li').first()
    await volume.getByRole('button', { name: 'Add chapter' }).click()
    await page.getByTestId('project-episode-new-title').fill('The tide goes out')
    await page.getByTestId('project-episode-new-save').click()

    await volume.getByRole('button', { name: 'Open pages' }).click()
    await volume.getByRole('button', { name: 'Add page' }).click()
    await page.locator('[data-testid^="project-page-new-name-"]').first().fill('1')
    await page.locator('[data-testid^="project-page-new-save-"]').first().click()

    const pageRow = volume.locator('[data-testid^="project-page-"]').first()

    // A panel created with the entry chosen through the picker the rest of LorEvolve uses.
    await pageRow.getByRole('button', { name: 'Add panel' }).click()
    await page.getByTestId('project-panel-new-description').fill('Alenna, close')

    const picker = page.getByTestId('project-panel-new-shows')
    await picker.getByRole('combobox').fill('Alenna')
    await page
      .getByRole('option', { name: /Alenna Vance/ })
      .first()
      .click()

    await page.getByTestId('project-panel-new-save').click()

    // The reference is shown as a link, and it leads to the entry.
    const shown = pageRow.locator('[data-testid^="project-panel-shows-"]').first()
    await expect(shown).toContainText('Alenna Vance')
    await shown.click()

    await page.waitForURL(`**/app/universes/${world.id}/lore/${entry.id}`)
    await expect(page.getByRole('heading', { name: 'Alenna Vance' })).toBeVisible()
  })
})
