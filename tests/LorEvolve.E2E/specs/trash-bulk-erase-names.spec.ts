import { expect, test } from '@playwright/test'
import { seeder, signUp, trashCount, world } from './support/trash'

/**
 * Issue #640. The bulk Delete permanently question names five rows at most, then how many more, and carries the count in
 * its title and its button. Cancel changes nothing. The same cap as the Lore bulk Delete permanently confirmation.
 */
const COUNT = 8

test.describe('the Trash bulk erase question names a few rows', () => {
  test('more than five selected: five names, and N more, the count in title and button', async ({
    page,
  }) => {
    await signUp(page)
    const universeId = await world(page)
    const seed = seeder(page, universeId)
    for (let index = 1; index <= COUNT; index += 1) {
      const entry = await seed.entry(`Relic ${String(index).padStart(2, '0')}`)
      await entry.bin()
    }
    await page.goto(`/app/universes/${universeId}/trash`)
    await page.getByTestId('trash-select').click()
    await page.getByTestId('trash-select-all').click()
    await page.getByTestId('trash-bulk-delete').click()

    const panel = page.getByTestId('trash-bulk-confirm')
    await expect(panel).toHaveAccessibleName(`Permanently delete ${COUNT} selected items?`)
    await expect(page.getByTestId('trash-bulk-list').locator('li')).toHaveCount(5)
    await expect(page.getByTestId('trash-bulk-more')).toHaveText(`and ${COUNT - 5} more`)
    await expect(page.getByTestId('trash-bulk-delete-confirm')).toHaveText(
      `Delete ${COUNT} permanently`,
    )

    await page.getByTestId('trash-bulk-cancel').click()
    await expect(panel).toHaveCount(0)
    expect(await trashCount(page, universeId)).toBe(COUNT)
  })
})
