import { expect, test, type Page, type TestInfo } from '@playwright/test'

/**
 * Issue #609: nested Lore and project types fold and unfold on the Types screen, a name search shows a match with the
 * types above it, and a flat list keeps the look it had. The folding is per screen and is not saved.
 */
const PASSWORD = 'Test-password-123!'

function unique(prefix: string) {
  return `${prefix}${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`
}

async function signUp(page: Page) {
  const username = unique('folder')
  await page.goto('/register')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Email').fill(`${username}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD)
  await page.getByLabel('Confirm password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.waitForURL('/app')
}

async function post(page: Page, path: string, data: object) {
  const response = await page.request.post(path, { data })
  expect(response.ok(), await response.text()).toBe(true)
  return (await response.json()) as { id: string }
}

/** Runes > Material > Metal, Runes > Glyphs, and a second root, Places. */
async function loreWorld(page: Page) {
  const universe = (
    await post(page, '/api/universes', {
      name: unique('Fold World '),
      description: null,
    })
  ).id
  const type = async (name: string, parent: string | null) =>
    (
      await post(page, `/api/universes/${universe}/entity-types`, {
        name,
        description: null,
        icon: null,
        accentColor: null,
        displayOrder: null,
        parent: { id: parent },
      })
    ).id
  const runes = await type('Runes', null)
  const material = await type('Material', runes)
  await type('Metal', material)
  await type('Glyphs', runes)
  await type('Places', null)
  return universe
}

const row = (page: Page, name: string) => page.locator(`li.types__row[data-type-name="${name}"]`)
const toggle = (page: Page, name: string) =>
  page.locator(`[data-testid="type-nested-toggle"][data-type-name="${name}"]`)

async function shot(page: Page, name: string, testInfo: TestInfo) {
  for (const [label, width] of [
    ['wide', 1280],
    ['phone', 390],
  ] as const) {
    await page.setViewportSize({ width, height: 900 })
    await testInfo.attach(`${name}-${label}`, {
      body: await page.screenshot(),
      contentType: 'image/png',
    })
  }
  await page.setViewportSize({ width: 1280, height: 900 })
}

test.describe('Types: fold nested types', () => {
  test('Lore types fold by branch, keep their place, and show a saved child', async ({
    page,
  }, testInfo) => {
    await signUp(page)
    const universe = await loreWorld(page)
    await page.goto(`/app/universes/${universe}/types`)

    // Leaves have no toggle; Runes says how many are nested directly.
    await expect(row(page, 'Metal')).toBeVisible()
    await expect(toggle(page, 'Metal')).toHaveCount(0)
    await expect(toggle(page, 'Runes')).toHaveAccessibleName(
      'Hide 2 types nested directly in Runes',
    )

    // Folding Material hides only Metal.
    await toggle(page, 'Material').click()
    await expect(toggle(page, 'Material')).toHaveAttribute('aria-expanded', 'false')
    await expect(row(page, 'Metal')).toHaveCount(0)
    await expect(row(page, 'Glyphs')).toBeVisible()

    // Folding Runes hides its whole branch; unfolding it leaves Material folded.
    await toggle(page, 'Runes').click()
    for (const name of ['Material', 'Metal', 'Glyphs']) await expect(row(page, name)).toHaveCount(0)
    await expect(row(page, 'Places')).toBeVisible()
    await shot(page, 'lore-folded', testInfo)
    await toggle(page, 'Runes').click()
    await expect(row(page, 'Material')).toBeVisible()
    await expect(row(page, 'Metal')).toHaveCount(0)

    // The keyboard: Enter and Space both toggle, and the focus stays.
    await toggle(page, 'Material').focus()
    await page.keyboard.press('Enter')
    await expect(row(page, 'Metal')).toBeVisible()
    await page.keyboard.press('Space')
    await expect(row(page, 'Metal')).toHaveCount(0)
    await expect(toggle(page, 'Material')).toBeFocused()

    // Edit still works on a shown row.
    await page.getByTestId('edit-type-Glyphs').click()
    await expect(page.getByRole('dialog')).toBeVisible()
    await page.keyboard.press('Escape')

    // Add child under the folded Material shows the new type.
    await page.getByTestId('add-child-Material').click()
    const dialog = page.getByRole('dialog')
    await dialog.getByTestId('type-name').fill('Alloy')
    await dialog.getByTestId('save-type').click()
    await expect(row(page, 'Alloy')).toBeVisible()
    await expect(toggle(page, 'Material')).toHaveAttribute('aria-expanded', 'true')

    // A reorder keeps the folding: fold Runes, move Places up, Runes stays folded.
    await toggle(page, 'Runes').click()
    await page.getByTestId('type-actions-Places').click()
    await page.getByTestId('move-up-item-Places').click()
    await expect(row(page, 'Material')).toHaveCount(0)
    await expect(toggle(page, 'Runes')).toHaveAttribute('aria-expanded', 'false')
  })

  test('the search shows a match with the types above it and leaves the folding alone', async ({
    page,
  }) => {
    await signUp(page)
    const universe = await loreWorld(page)
    await page.goto(`/app/universes/${universe}/types`)
    await toggle(page, 'Runes').click()

    await page.getByTestId('type-search').fill('metal')
    for (const name of ['Runes', 'Material', 'Metal']) await expect(row(page, name)).toBeVisible()
    await expect(row(page, 'Glyphs')).toHaveCount(0)
    await expect(row(page, 'Places')).toHaveCount(0)
    await expect(page.getByTestId('type-nested-toggle')).toHaveCount(0)

    await page.getByTestId('type-search').fill('zzz')
    await expect(page.getByTestId('type-search-none')).toContainText('No type matches')

    await page.getByTestId('type-search').fill('')
    await expect(row(page, 'Places')).toBeVisible()
    await expect(row(page, 'Material')).toHaveCount(0)
    await expect(toggle(page, 'Runes')).toHaveAttribute('aria-expanded', 'false')
  })

  test('a flat list has no toggle, no spacer and no search', async ({ page }) => {
    await signUp(page)
    const universe = (
      await post(page, '/api/universes', {
        name: unique('Flat World '),
        description: null,
      })
    ).id
    await page.goto(`/app/universes/${universe}/types`)
    await expect(page.getByTestId('type-list')).toBeVisible()
    await expect(page.getByTestId('type-nested-toggle')).toHaveCount(0)
    await expect(page.locator('.types__nestedspacer')).toHaveCount(0)
    await expect(page.getByTestId('type-search')).toHaveCount(0)
  })

  test('a game and another project fold on their own', async ({ page }, testInfo) => {
    await signUp(page)
    const universe = (
      await post(page, '/api/universes', {
        name: unique('Game World '),
        description: null,
      })
    ).id
    // Kind and lifecycle travel as numbers: 1 is Game and 1 is Active.
    const project = async (name: string) =>
      (
        await post(page, '/api/projects', {
          name,
          kind: 1,
          lifecycle: 1,
          subtype: null,
          summary: '',
          universeId: universe,
          expectedVersion: null,
        })
      ).id
    const type = async (projectId: string, name: string, parentId: string | null) =>
      (
        await post(page, `/api/projects/${projectId}/entity-types`, {
          name,
          description: null,
          icon: null,
          accentColor: null,
          parentId,
        })
      ).id
    const a = await project(unique('Alpha '))
    const aUnit = await type(a, 'Unit', null)
    await type(a, 'Infantry', aUnit)
    const b = await project(unique('Beta '))
    const bUnit = await type(b, 'Unit', null)
    await type(b, 'Cavalry', bUnit)

    await page.goto(`/app/universes/${universe}/types?context=gaming&game=${a}`)
    const aToggle = page.getByTestId(`project-type-nested-${aUnit}`)
    await expect(page.getByText('Infantry')).toBeVisible()
    await aToggle.click()
    await expect(page.getByText('Infantry')).toHaveCount(0)
    await shot(page, 'game-folded', testInfo)

    // Search shows the match under the folded type, and clearing folds it back.
    await page.getByTestId('type-search').fill('infan')
    await expect(page.getByText('Infantry')).toBeVisible()
    await page.getByTestId('type-search').fill('')
    await expect(page.getByText('Infantry')).toHaveCount(0)

    // The other game starts open.
    await page.getByTestId('types-game').selectOption(b)
    await expect(page.getByText('Cavalry')).toBeVisible()
    await expect(page.getByTestId(`project-type-nested-${bUnit}`)).toHaveAttribute(
      'aria-expanded',
      'true',
    )
  })
})
