import { expect, test, type Page } from '@playwright/test'
import { acceptConfirm, dismissConfirm } from './support/confirm'
import { invite, post, signUp, trashCount, world } from './support/trash'

/**
 * Issue #606. The owner deletes a selection of Lore entries for good from the selection bar, after one irreversible
 * confirmation that shows the full count. Delete permanently sits directly left of Move to trash and is the owner's only.
 * Fourteen entries make two pages at the smallest page size (12).
 */
const COUNT = 14

async function seed(page: Page, universeId: string, total = COUNT) {
  const types = (await (
    await page.request.get(`/api/universes/${universeId}/entity-types`)
  ).json()) as { id: string; name: string }[]
  const character = types.find((type) => type.name === 'Character')!.id
  for (let index = 1; index <= total; index++) {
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
const erase = (page: Page) => page.getByTestId('lore-erase-selected')

async function startSelecting(page: Page, address: string) {
  await page.goto(address)
  await expect(cards(page)).toHaveCount(12)
  await page.getByTestId('lore-select').click()
}

async function ownerWorld(page: Page, total = COUNT) {
  await signUp(page)
  const universeId = await world(page)
  return { universeId, address: await seed(page, universeId, total) }
}

test.describe('Lore bulk permanent delete', () => {
  test('Delete permanently is left of Move to trash; Cancel changes nothing', async ({ page }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
    await page.getByTestId('lore-select-all').click()
    await expect(count(page)).toContainText(`${COUNT} selected`)

    const eraseBox = (await erase(page).boundingBox())!
    const trashBox = (await page.getByTestId('lore-trash-selected').boundingBox())!
    expect(eraseBox.x + eraseBox.width).toBeLessThanOrEqual(trashBox.x + 1)
    expect(Math.abs(eraseBox.y - trashBox.y)).toBeLessThan(8)

    await erase(page).click()
    await dismissConfirm(page, `Delete ${COUNT} entries permanently?`)
    await expect(count(page)).toContainText(`${COUNT} selected`)
    expect(await trashCount(page, universeId)).toBe(0)
    await page.getByRole('button', { name: 'Next' }).click()
    await expect(cards(page)).toHaveCount(COUNT - 12)
  })

  test('a selection over two pages is deleted for good: not in Lore, not in the Trash', async ({
    page,
  }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
    await checks(page).nth(0).check()
    await checks(page).nth(1).check()
    await page.getByRole('button', { name: 'Next' }).click()
    // Page 2 holds the last two; until it is drawn, the first box is still page 1's, already checked.
    await expect(cards(page)).toHaveCount(2)
    await checks(page).nth(0).check()
    await expect(count(page)).toContainText('3 selected')

    await erase(page).click()
    await acceptConfirm(page, 'Delete 3 entries permanently?')
    await expect(page.getByTestId('lore-trashed')).toContainText('3 entries deleted permanently.')
    expect(await trashCount(page, universeId)).toBe(0)
    await page.goto(address)
    await expect(page.getByTestId('entity-card')).toHaveCount(COUNT - 3)
  })

  test('a move the server refuses keeps the rest selected and nothing is erased', async ({
    page,
  }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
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
    await erase(page).click()
    await acceptConfirm(page)
    await expect(count(page)).toContainText(`${COUNT - 1} selected`)
    await expect(count(page)).toContainText('Deleted 0 of 14')
    await expect(count(page)).toContainText('1 entry was already gone.')
    expect(await trashCount(page, universeId)).toBe(0)
  })

  test('an erase the server refuses keeps every row selected, says why and that they are in the Trash', async ({
    page,
  }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
    await page.getByTestId('lore-select-all').click()
    await page.route('**/trash/bulk-delete', (route) =>
      route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'The Trash changed.',
          status: 409,
          code: 'trash_selection_changed',
        }),
      }),
    )
    await erase(page).click()
    await acceptConfirm(page)
    await expect(count(page)).toContainText(`${COUNT} selected`)
    await expect(count(page)).toContainText('Deleted 0 of 14. 14 entries are still selected.')
    await expect(count(page)).toContainText(
      'The Trash changed before these items could be deleted.',
    )
    await expect(count(page)).toContainText('14 entries are in the Trash but not deleted')
    expect(await trashCount(page, universeId)).toBe(COUNT)

    // Try again: they are only erased now, not moved a second time.
    await page.unroute('**/trash/bulk-delete')
    await erase(page).click()
    await acceptConfirm(page, 'Delete 14 entries permanently?')
    await expect(page.getByTestId('lore-trashed')).toContainText('14 entries deleted permanently.')
    expect(await trashCount(page, universeId)).toBe(0)
  })

  test('after a refused erase, a row restored from the Trash and picked again is moved and erased', async ({
    page,
  }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
    await page.getByTestId('lore-select-all').click()
    await page.route('**/trash/bulk-delete', (route) =>
      route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'The Trash changed.',
          status: 409,
          code: 'trash_selection_changed',
        }),
      }),
    )
    await erase(page).click()
    await acceptConfirm(page)
    await expect(count(page)).toContainText(`${COUNT} selected`)
    // The run is over (all moved, none erased) before the Trash is read.
    await expect(count(page)).toContainText('Deleted 0 of 14.')
    await page.unroute('**/trash/bulk-delete')

    const trashed = (await (
      await page.request.get(`/api/universes/${universeId}/trash?pageSize=50`)
    ).json()) as { items: { id: string }[] }
    const restored = await page.request.post(
      `/api/universes/${universeId}/trash/${trashed.items[0].id}/restore`,
    )
    expect(restored.ok()).toBe(true)

    // The restore happened behind the page's back: another sort reads the list again (it keeps the dataset and the
    // selection), so the restored row is on the page and Select all is offered.
    await page.getByTestId('lore-sort').selectOption('name')
    await expect(cards(page)).toHaveCount(1)
    await page.getByTestId('lore-clear-selection').click()
    await page.getByTestId('lore-select-all').click()
    await expect(count(page)).toContainText('1 selected')
    await erase(page).click()
    await acceptConfirm(page, 'Delete 1 entry permanently?')
    await expect(page.getByTestId('lore-trashed')).toContainText('1 entry deleted permanently.')
    expect(await trashCount(page, universeId)).toBe(COUNT - 1)
  })

  test('picking a row while the run is going changes nothing: the run finishes with the selection it started with', async ({
    page,
  }) => {
    const { universeId, address } = await ownerWorld(page)
    await startSelecting(page, address)
    await page.getByTestId('lore-select-all').click()
    await page.route('**/entities/bulk-trash', async (route) => {
      await new Promise((resolve) => setTimeout(resolve, 1500))
      await route.continue()
    })
    await erase(page).click()
    await acceptConfirm(page)
    await expect(erase(page)).toHaveAttribute('aria-busy', 'true')
    await page.getByTestId('lore-clear-selection').click({ force: true })
    await expect(page.getByTestId('lore-trashed')).toContainText('14 entries deleted permanently.')
    expect(await trashCount(page, universeId)).toBe(0)
  })

  test('an erase refused on the first chunk of 101 keeps all 101 selected, with the reason and the Trash guidance', async ({
    page,
  }) => {
    test.setTimeout(120_000)
    const { address } = await ownerWorld(page, 101)
    await startSelecting(page, address)
    await page.getByTestId('lore-select-all').click()
    await expect(count(page)).toContainText('101 selected')
    await page.route('**/trash/bulk-delete', (route) =>
      route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'The Trash changed.',
          status: 409,
          code: 'trash_selection_changed',
        }),
      }),
    )
    await erase(page).click()
    await acceptConfirm(page, 'Delete 101 entries permanently?')
    await expect(count(page)).toContainText('101 selected')
    await expect(count(page)).toContainText('Deleted 0 of 101. 101 entries are still selected.')
    await expect(count(page)).toContainText(
      'The Trash changed before these items could be deleted.',
    )
    await expect(count(page)).toContainText('100 entries are in the Trash but not deleted')
  })

  test('an editor sees Move to trash and no Delete permanently', async ({ browser }) => {
    const owner = await (await browser.newContext()).newPage()
    const editor = await (await browser.newContext()).newPage()
    const { universeId, address } = await ownerWorld(owner)
    const email = await signUp(editor)
    await invite(owner, editor, `/api/universes/${universeId}/invitations`, email, 3)

    await startSelecting(editor, address)
    await checks(editor).nth(0).check()
    await expect(editor.getByTestId('lore-trash-selected')).toBeEnabled()
    await expect(erase(editor)).toHaveCount(0)
    await owner.context().close()
    await editor.context().close()
  })
})
