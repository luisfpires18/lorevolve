import { expect, test, type Page } from '@playwright/test'

/**
 * Issue #145: a project holds seasons, and episodes with their scripts.
 *
 * Since #600 and #666 no project kind reaches this legacy panel from a new project: a Comic's chapters, pages and
 * panels are nodes on the shared outline, and what stays here is that path and that no seasons are asked for.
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

/** Kind and lifecycle travel as numbers: 4 is Comic and 1 is Active. */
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

/** Saves the open node under a title and closes its drawer. */
async function save(page: Page, title: string) {
  const editor = page.getByTestId('project-node-editor')
  await editor.getByTestId('project-node-title').fill(title)
  await editor.getByTestId('project-node-save').click()
  await expect(editor).toHaveCount(0)
}

/** The id of the outline row holding a title. */
async function rowId(page: Page, title: string) {
  const row = page.getByTestId('project-outline').locator('li', { hasText: title }).last()
  return ((await row.getAttribute('data-testid')) ?? '').replace('project-node-', '')
}

/** A chapter holding one page, added from the outline. */
async function chapterWithPage(page: Page) {
  await page.getByTestId('project-node-add-chapter').click()
  await save(page, 'The tide goes out')
  const chapter = await rowId(page, 'The tide goes out')
  await page.getByTestId(`project-node-add-page-${chapter}`).click()
  await save(page, 'Splash')
  return rowId(page, 'Splash')
}

test.describe('Project seasons', () => {
  test('a comic adds chapters, pages and panels on the outline and asks for no seasons', async ({
    page,
  }) => {
    const seasons: string[] = []
    page.on('request', (request) => {
      if (/\/api\/.*\/seasons/.test(request.url())) seasons.push(request.url())
    })
    await signUp(page)
    const world = await universe(page)
    const book = await comic(page, world.id, 'manga')

    await page.goto(`/app/projects/${book.id}/structure`)
    await expect(page.getByTestId('project-outline')).toBeVisible()

    const sheet = await chapterWithPage(page)
    await page.getByTestId(`project-node-add-panel-${sheet}`).click()
    await save(page, 'Wide on the saltflats')

    await expect(page.getByTestId('project-outline')).toContainText('Wide on the saltflats')
    await expect(page.getByTestId('project-seasons')).toHaveCount(0)
    expect(seasons).toEqual([])

    // The manga template is the one offered, chosen by the subtype, on Entities, which holds the schema (#196).
    // From the tab bar, the way between a project's views (#271).
    await page.getByTestId('projecttab-entities').click()
    await expect(page.getByTestId('project-schema-offer')).toContainText('Chapter')
  })

  test('a panel is pointed at a lore entry from the screen, and the reference is kept', async ({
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
    const sheet = await chapterWithPage(page)
    await page.getByTestId(`project-node-add-panel-${sheet}`).click()
    await save(page, 'Alenna, close')
    const panel = await rowId(page, 'Alenna, close')

    // The page's editor points its panel at an entry through the picker the rest of LorEvolve uses.
    await page.getByTestId(`project-node-open-${sheet}`).click()
    const card = page.getByTestId(`comic-panel-${panel}`)
    await card.getByTestId(`project-panel-shows-change-${panel}`).click()
    const picker = card.getByTestId(`project-panel-shows-picker-${panel}`)
    await picker.getByTestId('picker-input').fill('Alenna')
    await picker.getByTestId('picker-option-Alenna Vance').click()
    await card.getByTestId(`comic-panel-${panel}-save`).click()
    await expect(card.getByTestId(`comic-panel-${panel}-status`)).toBeVisible()

    // The node keeps the entry's id, and the reopened page names it.
    await page.reload()
    await page.getByTestId(`project-node-open-${sheet}`).click()
    await expect(card.getByTestId(`project-panel-shows-${panel}`)).toContainText('Alenna Vance')
    const stored = await api<{ canonEntityId: string }>(
      page,
      'GET',
      `/api/projects/${book.id}/structure/${panel}`,
    )
    expect(stored.canonEntityId).toBe(entry.id)
  })
})
