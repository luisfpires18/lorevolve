import { expect, test, type Page } from '@playwright/test'

/**
 * Issue #620: "Import lore entity" on a game entry says what it did. An empty lore entity says nothing was imported,
 * and a lore entity with fields the game cannot hold says which fields came across and which did not.
 */

const PASSWORD = 'Test-password-123!'

function unique(prefix: string) {
  return `${prefix}${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`
}

async function signUp(page: Page) {
  const username = unique('loreimp')
  await page.goto('/register')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Email').fill(`${username}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD)
  await page.getByLabel('Confirm password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.waitForURL('/app')
}

async function api<T>(page: Page, method: string, path: string, data?: object) {
  const response = await page.request.fetch(path, { method, data })
  expect(response.ok(), `${method} ${path}`).toBe(true)
  return (await response.json()) as T
}

type Field = { id: string; name: string }

/** Short text is kind 0 on the wire. A field is added to a lore type or a game type by the same body. */
async function addField(page: Page, path: string, name: string, extra: object = {}) {
  const body = { name, kind: 0, isRequired: false, ...extra }
  return (await api<{ fields: Field[] }>(page, 'POST', path, body)).fields.find(
    (field) => field.name === name,
  )!
}

async function setUp(page: Page, gameFields: string[], loreFields: string[]) {
  await signUp(page)
  const world = await api<{ id: string }>(page, 'POST', '/api/universes', {
    name: unique('Impworld '),
    description: null,
  })
  const game = await api<{ id: string }>(page, 'POST', '/api/projects', {
    name: unique('Game '),
    kind: 1,
    lifecycle: 1,
    subtype: null,
    summary: '',
    universeId: world.id,
    expectedVersion: null,
  })
  const gameType = await api<{ id: string }>(
    page,
    'POST',
    `/api/projects/${game.id}/entity-types`,
    {
      name: 'Hero',
      description: null,
      icon: null,
      accentColor: null,
      parentId: null,
    },
  )
  for (const name of gameFields) {
    await addField(page, `/api/projects/${game.id}/entity-types/${gameType.id}/fields`, name, {
      options: null,
      imageShape: null,
    })
  }
  const entry = await api<{ id: string }>(page, 'POST', `/api/projects/${game.id}/entities`, {
    entityTypeId: gameType.id,
    name: 'Aria in the game',
    summary: null,
  })

  const loreType = await api<{ id: string }>(
    page,
    'POST',
    `/api/universes/${world.id}/entity-types`,
    {
      name: 'Hero',
      description: null,
      icon: null,
      accentColor: null,
    },
  )
  const fields: { fieldDefinitionId: string; text: string }[] = []
  for (const name of loreFields) {
    const field = await addField(
      page,
      `/api/universes/${world.id}/entity-types/${loreType.id}/fields`,
      name,
    )
    fields.push({ fieldDefinitionId: field.id, text: `${name} of Aria` })
  }
  await api(page, 'POST', `/api/universes/${world.id}/entities`, {
    entityTypeId: loreType.id,
    name: 'Aria',
    summary: null,
    canonStatus: 2,
    aliases: [],
    tags: [],
    fields,
  })
  await page.goto(`/app/universes/${world.id}/game-entities/${game.id}/${entry.id}`)
  await expect(page.getByTestId('entry-name')).toHaveText('Aria in the game')
  return { projectId: game.id, entryId: entry.id, typeId: gameType.id }
}

async function importAria(page: Page) {
  await page.getByTestId('import-lore-entity').click()
  await page.getByTestId('import-lore-search').fill('Aria')
  await page.getByTestId('import-lore-option').first().click()
}

test.describe('Game entity lore import', () => {
  test('a lore entity with no values says nothing was imported and the entry stays as it was', async ({
    page,
  }) => {
    await setUp(page, ['Notes'], [])
    await importAria(page)

    const outcome = page.getByTestId('entry-import-outcome')
    await expect(outcome).toContainText('Nothing was imported from Aria.')
    await expect(outcome).toContainText('same name and kind')
    await expect(page.getByTestId('entry-name')).toHaveText('Aria in the game')
    await expect(page.getByTestId('entry-error')).toHaveCount(0)
  })

  test('a lore entity with a field the game lacks names what came across and what did not', async ({
    page,
  }) => {
    await setUp(page, ['Notes'], ['Notes', 'Mood'])
    await importAria(page)

    const outcome = page.getByTestId('entry-import-outcome')
    await expect(outcome).toContainText('Imported from Aria: Notes.')
    await expect(outcome).toContainText('Not imported: Mood.')
    await expect(page.getByText('Notes of Aria')).toBeVisible()
    await expect(page.getByTestId('entry-error')).toHaveCount(0)
  })

  test('an entry changed elsewhere says nothing was imported and shows the latest version', async ({
    page,
  }) => {
    const { projectId, entryId, typeId } = await setUp(page, ['Notes'], ['Notes'])
    // Another tab saves the entry first, so the open page holds an old version.
    const current = await api<{ version: number }>(
      page,
      'GET',
      `/api/projects/${projectId}/entities/${entryId}`,
    )
    await api(page, 'PUT', `/api/projects/${projectId}/entities/${entryId}`, {
      entityTypeId: typeId,
      name: 'Aria renamed',
      summary: null,
      canonEntityId: null,
      fields: [],
      expectedVersion: current.version,
    })
    await importAria(page)

    await expect(page.getByTestId('entry-import-outcome')).toContainText(
      'It now shows the latest version.',
    )
    await expect(page.getByTestId('entry-name')).toHaveText('Aria renamed')
  })

  test('when the latest version cannot be read, the message does not claim it is shown', async ({
    page,
  }) => {
    const { projectId, entryId, typeId } = await setUp(page, ['Notes'], ['Notes'])
    const current = await api<{ version: number }>(
      page,
      'GET',
      `/api/projects/${projectId}/entities/${entryId}`,
    )
    await api(page, 'PUT', `/api/projects/${projectId}/entities/${entryId}`, {
      entityTypeId: typeId,
      name: 'Aria renamed',
      summary: null,
      canonEntityId: null,
      fields: [],
      expectedVersion: current.version,
    })
    await page.route(`**/api/projects/${projectId}/entities/${entryId}`, (route) =>
      route.request().method() === 'GET' ? route.abort() : route.continue(),
    )
    await importAria(page)

    const outcome = page.getByTestId('entry-import-outcome')
    await expect(outcome).toContainText('Reload the page to see the latest version')
    await expect(outcome).not.toContainText('now shows the latest version')
  })
})
