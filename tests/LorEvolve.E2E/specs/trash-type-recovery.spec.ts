import { expect, test, type Page } from '@playwright/test'
import { acceptConfirm } from './support/confirm'
import { post, signUp, trash, world } from './support/trash'

/**
 * #610 (child #639): a Lore type whose entries are all in the Trash can be deleted; the Trash then says "type deleted"
 * on each of them, and Restore opens a drawer that asks for another type - Move to existing type or Create another type -
 * and where each field goes. Cancel leaves the entry in the Trash.
 */

interface TypeField {
  id: string
  name: string
}

async function fieldOf(page: Page, universeId: string, typeId: string, name: string) {
  const response = await page.request.post(
    `/api/universes/${universeId}/entity-types/${typeId}/fields`,
    {
      data: {
        name,
        kind: 0,
        isRequired: false,
        displayOrder: 0,
        defaultValue: null,
        options: null,
      },
    },
  )
  expect(response.ok()).toBe(true)
  return ((await response.json()) as { fields: TypeField[] }).fields.find(
    (field) => field.name === name,
  )!
}

async function newType(page: Page, universeId: string, name: string) {
  return post(page, `/api/universes/${universeId}/entity-types`, {
    name,
    description: null,
    icon: null,
    accentColor: null,
    displayOrder: null,
  })
}

async function entry(
  page: Page,
  universeId: string,
  typeId: string,
  name: string,
  hull: TypeField,
) {
  return post(page, `/api/universes/${universeId}/entities`, {
    entityTypeId: typeId,
    name,
    summary: null,
    canonStatus: 1,
    aliases: [],
    tags: [],
    fields: [{ fieldDefinitionId: hull.id, text: `${name} oak` }],
  })
}

async function stored(page: Page, universeId: string, entryId: string) {
  const response = await page.request.get(`/api/universes/${universeId}/entities/${entryId}`)
  expect(response.ok()).toBe(true)
  return (await response.json()) as {
    entityTypeId: string
    fields: { fieldDefinitionId: string; text: string | null }[]
  }
}

test('a type used only in the Trash is deleted, and its entries come back through Move, Create another type or not at all', async ({
  page,
}) => {
  test.setTimeout(120_000)
  await signUp(page)
  const universeId = await world(page)
  const u = `/api/universes/${universeId}`
  const vessel = await newType(page, universeId, 'Vessel')
  const hull = await fieldOf(page, universeId, vessel, 'Hull')
  const ids: Record<string, string> = {}
  for (const name of ['Wren', 'Kite', 'Moth']) {
    ids[name] = await entry(page, universeId, vessel, name, hull)
    await trash(page, `${u}/entities/${ids[name]}`)
  }
  const boat = await newType(page, universeId, 'Boat')
  const boatHull = await fieldOf(page, universeId, boat, 'Hull')

  // Deleting it asks once and says what happens to the entries in the Trash.
  await page.goto(`/app/universes/${universeId}/types`)
  await page.getByTestId('type-actions-Vessel').click()
  await page.getByTestId('delete-type-Vessel').click()
  await acceptConfirm(page, 'Its 3 entries in the Trash stay there')
  await expect(page.locator('.types__row[data-type-name="Vessel"]')).toHaveCount(0)

  await page.goto(`/app/universes/${universeId}/trash`)
  await expect(page.getByTestId('trash-row-Wren').getByTestId('trash-type-deleted')).toHaveText(
    ' (type deleted)',
  )

  // Move to existing type: the same-named field is chosen for it, and Restore brings it back there.
  await page.getByTestId('restore-Wren').click()
  const drawer = page.getByTestId('type-recovery')
  await expect(drawer.getByTestId('type-recovery-warning')).toContainText('Vessel')
  await drawer.getByTestId('type-recovery-type').selectOption({ label: 'Boat' })
  await expect(drawer.getByTestId('type-recovery-field-Hull')).toHaveValue(boatHull.id)
  await drawer.getByTestId('type-recovery-restore').click()
  await expect(drawer).toHaveCount(0)
  await expect(page.getByTestId('trash-message')).toContainText('Wren')
  await expect(page.getByTestId('trash-row-Wren')).toHaveCount(0)
  const wren = await stored(page, universeId, ids.Wren)
  expect(wren.entityTypeId).toBe(boat)
  expect(wren.fields.find((field) => field.fieldDefinitionId === boatHull.id)?.text).toBe(
    'Wren oak',
  )

  // Cancel restores nothing: the entry is still in the Trash.
  await page.getByTestId('restore-Kite').click()
  await expect(drawer).toBeVisible()
  await drawer.getByTestId('type-recovery-cancel').click()
  await expect(drawer).toHaveCount(0)
  await expect(page.getByTestId('trash-message')).toContainText('“Kite” is still in the Trash.')
  await expect(page.getByTestId('trash-row-Kite')).toBeVisible()

  // Create another type: a copy named as the deleted one, its fields chosen, then Restore.
  await page.getByTestId('restore-Moth').click()
  await drawer.getByTestId('type-recovery-create').click()
  await expect(drawer.getByTestId('type-recovery-name')).toHaveValue('Vessel')
  await drawer.getByTestId('type-recovery-create-type').click()
  await expect(drawer.getByTestId('type-recovery-created')).toContainText('Vessel')
  await expect(drawer.getByTestId('type-recovery-field-Hull')).not.toHaveValue('')
  await drawer.getByTestId('type-recovery-restore').click()
  await expect(drawer).toHaveCount(0)
  await expect(page.getByTestId('trash-row-Moth')).toHaveCount(0)
  const types = (await (await page.request.get(`${u}/entity-types`)).json()) as {
    id: string
    name: string
  }[]
  const copy = types.find((type) => type.name === 'Vessel')!
  expect((await stored(page, universeId, ids.Moth)).entityTypeId).toBe(copy.id)
})

test('a selected entry asks the publication question before recovery, and restore private unpublishes it afterwards', async ({
  page,
}) => {
  test.setTimeout(120_000)
  await signUp(page)
  const universeId = await world(page)
  const u = `/api/universes/${universeId}`
  const vessel = await newType(page, universeId, 'Vessel')
  const hull = await fieldOf(page, universeId, vessel, 'Hull')
  const boat = await newType(page, universeId, 'Boat')
  const boatHull = await fieldOf(page, universeId, boat, 'Hull')
  const ids: Record<string, string> = {}
  for (const name of ['Wren', 'Kite']) {
    ids[name] = await entry(page, universeId, vessel, name, hull)
    expect((await page.request.post(`${u}/entities/${ids[name]}/publish`)).ok()).toBe(true)
    await trash(page, `${u}/entities/${ids[name]}`)
  }
  await page.goto(`/app/universes/${universeId}/types`)
  await page.getByTestId('type-actions-Vessel').click()
  await page.getByTestId('delete-type-Vessel').click()
  await acceptConfirm(page, 'Its 2 entries in the Trash stay there')
  await page.goto(`/app/universes/${universeId}/trash`)

  const visibility = async (name: string) =>
    (
      (await (await page.request.get(`${u}/entities/${ids[name]}/publication`)).json()) as {
        visibility: number
      }
    ).visibility
  const drawer = page.getByTestId('type-recovery')

  // Restore private: the question comes first, the drawer next, and the entry is private when it is done.
  await page.getByTestId('restore-Wren').click()
  await expect(page.getByTestId('trash-publication-confirm')).toBeVisible()
  await page.getByTestId('trash-confirm-private').click()
  await drawer.getByTestId('type-recovery-type').selectOption({ label: 'Boat' })
  await expect(drawer.getByTestId('type-recovery-field-Hull')).toHaveValue(boatHull.id)
  await drawer.getByTestId('type-recovery-restore').click()
  await expect(drawer).toHaveCount(0)
  await expect(page.getByTestId('trash-message')).toContainText('It is private now.')
  expect(await visibility('Wren')).toBe(0)

  // The other answer keeps it selected.
  await page.getByTestId('restore-Kite').click()
  await page.getByTestId('trash-confirm-restore').click()
  await drawer.getByTestId('type-recovery-type').selectOption({ label: 'Boat' })
  await expect(drawer.getByTestId('type-recovery-field-Hull')).toHaveValue(boatHull.id)
  await drawer.getByTestId('type-recovery-restore').click()
  await expect(drawer).toHaveCount(0)
  expect(await visibility('Kite')).toBe(1)
})
