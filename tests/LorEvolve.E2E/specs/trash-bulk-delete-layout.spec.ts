import { expect, test, type Page } from '@playwright/test'
import { row, seeder, sideways, signUp, world } from './support/trash'

/**
 * Split from `trash-bulk-delete.spec.ts` (#628, 500-line cap): the Trash's Select bar, Select all included, and the
 * bulk question fit at every width, in both themes and at 200%, with names isolated.
 */
function bulkDelete(page: Page) {
  return page.getByTestId('trash-bulk-delete')
}

function selectedCount(page: Page) {
  return page.getByTestId('trash-selected-count')
}

function confirmPanel(page: Page) {
  return page.getByTestId('trash-bulk-confirm')
}

test.describe('deleting a selection from the Trash permanently: layout', () => {
  test('selecting and the question fit at every width, in both themes and at 200%, names isolated', async ({
    browser,
  }) => {
    // Seven sizes in two themes, each a fresh browser context.
    test.setTimeout(240_000)
    const setup = await browser.newContext()
    const page = await setup.newPage()
    await signUp(page)
    const universeId = await world(page)
    const seed = seeder(page, universeId)
    const rtlName = 'עידן האור הגדול והארוך מאוד'
    const longName =
      'The Exceedingly Long and Winding Chronicle of the Seven Drowned Crowns of Vael'
    const saga = await seed.story('Sizing Saga')
    for (const name of ['One', 'Two', 'Three']) await (await saga.scene(`Scene ${name}`)).bin()
    for (const name of ['One', 'Two']) await (await saga.arc(`Arc ${name}`)).bin()
    await (await seed.rule('Sizing Rule')).bin()
    for (const name of ['Alpha', 'Beta', 'Gamma', 'Delta'])
      await (await seed.entry(`Relic ${name}`)).bin()
    // Binned last, so they are the newest rows and among the five names the question shows.
    const rtl = await seed.entry(rtlName)
    await rtl.bin()
    const long = await seed.story(longName)
    await long.bin()
    const state = await setup.storageState()
    await setup.close()

    for (const theme of ['light', 'dark']) {
      for (const size of [
        { width: 1440, height: 900, deviceScaleFactor: 1 },
        { width: 1024, height: 768, deviceScaleFactor: 1 },
        { width: 820, height: 1180, deviceScaleFactor: 1 },
        { width: 640, height: 900, deviceScaleFactor: 1 },
        { width: 390, height: 844, deviceScaleFactor: 1 },
        { width: 360, height: 800, deviceScaleFactor: 1 },
        // 200%: a 1280x900 window at double zoom lays out at 640x450 CSS pixels.
        { width: 640, height: 450, deviceScaleFactor: 2 },
      ]) {
        const context = await browser.newContext({
          viewport: { width: size.width, height: size.height },
          deviceScaleFactor: size.deviceScaleFactor,
          storageState: state,
        })
        await context.addInitScript((t) => localStorage.setItem('lorevolve-theme', t), theme)
        const sized = await context.newPage()
        const where = `${theme} ${size.width}@${size.deviceScaleFactor}x`

        await sized.goto(`/app/universes/${universeId}/trash`)
        await expect(sized.locator('html')).toHaveAttribute('data-theme', theme)
        await expect(sized.getByTestId('trash-list').locator('li'), where).toHaveCount(12)
        await sized.getByTestId('trash-select').click()
        await sized.getByTestId('trash-select-page').click()
        await expect(selectedCount(sized)).toHaveText('12 selected')

        // The name keeps its own direction inside the row.
        await expect(row(sized, rtlName).locator('.trash__name bdi')).toHaveText(rtlName)

        // Every checkbox is on screen and big enough to hit; its row, the label, is the larger target.
        for (const box of await sized.getByRole('checkbox').all()) {
          await box.scrollIntoViewIfNeeded()
          const rect = (await box.boundingBox())!
          expect(rect.width, where).toBeGreaterThanOrEqual(18)
          expect(rect.x + rect.width, where).toBeLessThanOrEqual(size.width)
          expect(rect.x, where).toBeGreaterThanOrEqual(0)
        }
        const label = (await row(sized, rtlName).locator('.trash__pick').boundingBox())!
        expect(label.height, where).toBeGreaterThanOrEqual(40)

        // The bar's controls all fit, the red one included.
        for (const id of [
          'trash-bulk-delete',
          'trash-select-page',
          'trash-select-all',
          'trash-clear-selection',
          'trash-select-done',
        ]) {
          const rect = (await sized.getByTestId(id).boundingBox())!
          expect(rect.x, `${where} ${id}`).toBeGreaterThanOrEqual(0)
          expect(rect.x + rect.width, `${where} ${id}`).toBeLessThanOrEqual(size.width)
        }
        await expect(bulkDelete(sized)).toHaveText('Delete permanently (12)')
        expect(await sideways(sized), where).toBeLessThanOrEqual(0)

        // The question, open, with all twelve: names wrap and isolated, both buttons reachable and inside.
        await bulkDelete(sized).click()
        const panel = confirmPanel(sized)
        await expect(panel).toBeFocused()
        await expect(panel.locator('.trash__bulklist bdi', { hasText: rtlName })).toHaveCount(1)
        await expect(panel.locator('.trash__bulklist bdi', { hasText: longName })).toHaveCount(1)
        for (const id of ['trash-bulk-delete-confirm', 'trash-bulk-cancel']) {
          const button = panel.getByTestId(id)
          await button.scrollIntoViewIfNeeded()
          await expect(button).toBeInViewport()
          const rect = (await button.boundingBox())!
          expect(rect.x, `${where} ${id}`).toBeGreaterThanOrEqual(0)
          expect(rect.x + rect.width, `${where} ${id}`).toBeLessThanOrEqual(size.width)
        }
        expect(await sideways(sized), where).toBeLessThanOrEqual(0)
        await panel.getByTestId('trash-bulk-cancel').click()
        await expect(bulkDelete(sized)).toBeFocused()

        await context.close()
      }
    }
  })
})
