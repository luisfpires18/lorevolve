import { expect, test, type Page } from '@playwright/test'
import { acceptConfirm } from './support/confirm'
import { post, signUp, world } from './support/trash'

/**
 * Issue #627 (child 3 of #605). The Lore list keeps what is selected across pages and sorting, clears it with a notice when
 * the dataset changes (search, filter), offers Select all over every matching entry, and moves the whole selection to the
 * Trash. Fourteen entries make two pages at the smallest page size (12).
 */
const COUNT = 14

async function seeded(page: Page) {
  await signUp(page)
  const universeId = await world(page)
  const types = (await (
    await page.request.get(`/api/universes/${universeId}/entity-types`)
  ).json()) as {
    id: string
    name: string
  }[]
  const character = types.find((type) => type.name === 'Character')!.id
  for (let index = 1; index <= COUNT; index++) {
    await post(page, `/api/universes/${universeId}/entities`, {
      entityTypeId: character,
      name: `Wanderer ${String(index).padStart(2, '0')}`,
      summary: null,
      canonStatus: 1,
      aliases: [],
      tags: [],
      fields: [],
    })
  }
  return `/app/universes/${universeId}/lore?type=${character}`
}

const cards = (page: Page) => page.getByTestId('entity-card')
const checks = (page: Page) => page.getByTestId('entity-select')
const count = (page: Page) => page.getByTestId('lore-selected-count')

async function startSelecting(page: Page, address: string) {
  await page.goto(address)
  await expect(cards(page)).toHaveCount(12)
  await page.getByTestId('lore-select').click()
}

test.describe('Lore selection across pages', () => {
  test('select on pages 1 and 2, back to page 1: the count is kept; sorting keeps it too', async ({
    page,
  }) => {
    await startSelecting(page, await seeded(page))
    await checks(page).nth(0).check()
    await checks(page).nth(1).check()
    await page.getByRole('button', { name: 'Next' }).click()
    await expect(page).toHaveURL(/page=2/)
    await expect(count(page)).toContainText('2 selected')
    // Page 2 holds the last two; until it is drawn, the first box is still page 1's, already checked.
    await expect(cards(page)).toHaveCount(2)
    await checks(page).nth(0).check()
    await expect(count(page)).toContainText('3 selected')
    await page.getByRole('button', { name: 'Previous' }).click()
    await expect(count(page)).toContainText('3 selected')
    await expect(checks(page).nth(0)).toBeChecked()

    await page.getByTestId('lore-sort').selectOption('name')
    await expect(count(page)).toContainText('3 selected')
    await expect(count(page)).not.toContainText('cleared')
  })

  test('search and filter clear the selection and say so; Clear empties every page', async ({
    page,
  }) => {
    await startSelecting(page, await seeded(page))
    await page.getByTestId('lore-select-all').click()
    await expect(count(page)).toContainText(`${COUNT} selected`)

    await page.getByLabel('Filter entries').fill('Wanderer 0')
    await expect(cards(page)).toHaveCount(9)
    await expect(count(page)).toContainText('the selection was cleared')
    await expect(page.getByTestId('lore-trash-selected')).toBeDisabled()

    await page.getByLabel('Filter entries').fill('')
    await expect(cards(page)).toHaveCount(12)
    await page.getByTestId('lore-select-all').click()
    await page.getByRole('button', { name: 'Next' }).click()
    await page.getByTestId('lore-clear-selection').click()
    await expect(checks(page).first()).not.toBeChecked()
    await page.getByRole('button', { name: 'Previous' }).click()
    await expect(checks(page).first()).not.toBeChecked()
    await expect(page.getByTestId('lore-trash-selected')).toBeDisabled()
  })

  test('Select all counts every matching entry, a single one can be deselected, then Move to trash moves them all', async ({
    page,
  }) => {
    await startSelecting(page, await seeded(page))
    const selectAll = page.getByTestId('lore-select-all')
    await selectAll.click()
    await expect(count(page)).toContainText(`${COUNT} selected`)
    await expect(selectAll).toBeDisabled()

    await checks(page).nth(0).uncheck()
    await expect(count(page)).toContainText(`${COUNT - 1} selected`)
    await expect(selectAll).toBeEnabled()
    await selectAll.click()
    await expect(count(page)).toContainText(`${COUNT} selected`)

    await page.getByTestId('lore-trash-selected').click()
    await acceptConfirm(page, `Move ${COUNT} entries to the Trash?`)
    await expect(page.getByTestId('lore-trashed')).toContainText(
      `${COUNT} entries moved to the Trash.`,
    )
    await expect(cards(page)).toHaveCount(0)
  })

  test('a chunk the server refuses keeps the rest selected and says what was already gone', async ({
    page,
  }) => {
    await startSelecting(page, await seeded(page))
    await page.getByTestId('lore-select-all').click()
    await page.route('**/entities/bulk-trash', (route) =>
      route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'One or more validation errors occurred.',
          status: 400,
          errors: { 'entityIds[0]': ['This entry is not in Lore any more.'] },
        }),
      }),
    )
    await page.getByTestId('lore-trash-selected').click()
    await acceptConfirm(page)
    await expect(count(page)).toContainText(`${COUNT - 1} selected`)
    await expect(count(page)).toContainText('Moved 0 of 14')
    await expect(count(page)).toContainText('1 entry was already gone.')
    await expect(page.getByTestId('lore-selectbar')).toBeVisible()
  })

  test('Select all fits the bar on a phone', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await startSelecting(page, await seeded(page))
    await expect(page.getByTestId('lore-select-all')).toBeVisible()
    const sideways = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    )
    expect(sideways).toBeLessThanOrEqual(0)
  })
})
