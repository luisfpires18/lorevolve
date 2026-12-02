import { expect, test, type Page } from '@playwright/test'
import { seeder, signUp, trashCount, world } from './support/trash'

/**
 * Issue #628 (child 4 of #605). The Trash keeps what is selected across pages, offers Select all over every row, and
 * erases the whole selection. Thirteen binned entries make two pages (12 a page). The chunked run and the stale-selection
 * reconcile are proved by `bulkEraseRun.test.ts`; the single-chunk 409 by `trash-bulk-delete.spec.ts`.
 */
const COUNT = 13

async function seeded(page: Page) {
  await signUp(page)
  const universeId = await world(page)
  const seed = seeder(page, universeId)
  for (let index = 1; index <= COUNT; index += 1) {
    const entry = await seed.entry(`Relic ${String(index).padStart(2, '0')}`)
    await entry.bin()
  }
  await page.goto(`/app/universes/${universeId}/trash`)
  await expect(page.getByTestId('trash-list').locator('li')).toHaveCount(12)
  await page.getByTestId('trash-select').click()
  return universeId
}

const count = (page: Page) => page.getByTestId('trash-selected-count')
const checked = (page: Page) => page.getByRole('checkbox', { checked: true })
const next = (page: Page) => page.getByRole('button', { name: 'Next' }).click()
const previous = (page: Page) => page.getByRole('button', { name: 'Previous' }).click()

test.describe('Trash selection across pages', () => {
  test('select on pages 1 and 2, back to page 1: the count is kept; Clear empties every page', async ({
    page,
  }) => {
    await seeded(page)
    await page.getByTestId('select-Relic 13').check()
    await page.getByTestId('select-Relic 12').check()
    await next(page)
    await expect(count(page)).toHaveText('2 selected')
    await page.getByTestId('select-Relic 01').check()
    await expect(count(page)).toHaveText('3 selected')
    await previous(page)
    await expect(count(page)).toHaveText('3 selected')
    await expect(checked(page)).toHaveCount(2)

    await page.getByTestId('trash-clear-selection').click()
    await expect(count(page)).toHaveText('Select rows to delete them permanently.')
    await next(page)
    await expect(checked(page)).toHaveCount(0)
  })

  test('Select all selects every row, then one question erases all of them', async ({ page }) => {
    const universeId = await seeded(page)
    await page.getByTestId('trash-select-all').click()
    await expect(count(page)).toHaveText(`${COUNT} selected`)
    await expect(page.getByTestId('trash-select-all')).toBeDisabled()
    await expect(page.getByTestId('trash-bulk-delete')).toBeFocused()
    await next(page)
    await expect(checked(page)).toHaveCount(1)

    await page.getByTestId('trash-bulk-delete').click()
    await expect(page.getByTestId('trash-bulk-list').locator('li')).toHaveCount(5)
    await expect(page.getByTestId('trash-bulk-more')).toHaveText(`and ${COUNT - 5} more`)
    await page.getByTestId('trash-bulk-delete-confirm').click()
    await expect(page.getByTestId('trash-message')).toHaveText(
      `${COUNT} items were permanently deleted.`,
    )
    await expect(page.getByTestId('trash-empty')).toBeVisible()
    expect(await trashCount(page, universeId)).toBe(0)
  })
})
