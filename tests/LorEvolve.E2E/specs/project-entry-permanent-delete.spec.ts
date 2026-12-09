import { expect, test, type Page } from '@playwright/test'
import { invite, post, signUp, world } from './support/trash'

/**
 * Issue #698. The move-to-Trash question of a project's entry offers "Delete permanently" as a Lore entry's does: to the
 * owner only, behind the irreversible second stage, and an erased entry returns its author to the project's list.
 */
const dialog = (page: Page) => page.getByTestId('confirm-dialog')

const KINDS = [
  { label: 'Game', kind: 1, list: (p: string) => `game-entities/${p}` },
  { label: 'Film', kind: 3, list: (p: string) => `projects/${p}/entities` },
  { label: 'Comic', kind: 4, list: (p: string) => `projects/${p}/entities` },
]

async function seed(page: Page, universeId: string, kind: number) {
  const projectId = await post(page, '/api/projects', {
    name: 'Erasure project',
    kind,
    lifecycle: 1,
    subtype: null,
    summary: '',
    universeId,
    expectedVersion: null,
  })
  const entityTypeId = await post(page, `/api/projects/${projectId}/entity-types`, {
    name: 'Hero',
    description: null,
    icon: null,
    accentColor: null,
    parentId: null,
  })
  const entry = (name: string) =>
    post(page, `/api/projects/${projectId}/entities`, { entityTypeId, name, summary: null })
  return { projectId, entry }
}

async function openQuestion(page: Page, path: string) {
  await page.goto(path)
  await page.getByTestId('entity-actions').click()
  await page.getByTestId('trash-entity').click()
  await expect(dialog(page)).toBeVisible()
}

async function trashed(page: Page, universeId: string) {
  const response = await page.request.get(`/api/universes/${universeId}/trash`)
  return await response.text()
}

for (const { label, kind, list } of KINDS) {
  test(`a ${label} entry: Cancel and Escape keep it, Delete permanently erases it`, async ({
    page,
  }) => {
    await signUp(page)
    const universeId = await world(page)
    const { projectId, entry } = await seed(page, universeId, kind)
    const id = await entry('Thalia of the Reeds')
    const listPath = `/app/universes/${universeId}/${list(projectId)}`
    const status = async () =>
      (await page.request.get(`/api/projects/${projectId}/entities/${id}`)).status()

    await openQuestion(page, `${listPath}/${id}`)
    await expect(dialog(page)).toContainText('It leaves this project')
    await expect(dialog(page)).not.toContainText('your lore')
    await expect(dialog(page).getByTestId('confirm-dialog-confirm')).toHaveText('Move to Trash')
    await expect(dialog(page).getByTestId('confirm-dialog-permanent')).toHaveText(
      'Delete permanently',
    )
    await dialog(page).getByTestId('confirm-dialog-permanent').click()
    await expect(dialog(page)).toHaveAttribute('data-variant', 'destructive')
    await expect(dialog(page)).toContainText('cannot be undone')
    await expect(dialog(page).getByTestId('confirm-dialog-cancel')).toBeFocused()
    await dialog(page).getByTestId('confirm-dialog-cancel').click()
    await expect(dialog(page)).toHaveCount(0)
    expect(await status()).toBe(200)

    await openQuestion(page, `${listPath}/${id}`)
    await dialog(page).getByTestId('confirm-dialog-permanent').click()
    await page.keyboard.press('Escape')
    await expect(dialog(page)).toHaveCount(0)
    expect(await status()).toBe(200)

    await openQuestion(page, `${listPath}/${id}`)
    await dialog(page).getByTestId('confirm-dialog-permanent').click()
    await dialog(page).getByTestId('confirm-dialog-confirm').click()
    await page.waitForURL((url) => url.pathname === listPath)
    expect(await status()).toBe(404)
    expect(await trashed(page, universeId)).not.toContain(id)

    // Move to Trash is still the plain way out, and still leads to the Trash.
    const kept = await entry('Marek the Ferryman')
    await openQuestion(page, `${listPath}/${kept}`)
    await dialog(page).getByTestId('confirm-dialog-confirm').click()
    await page.waitForURL(`**/universes/${universeId}/trash`)
    expect(await trashed(page, universeId)).toContain(kept)
  })
}

test('an editor can move a project entry to the Trash but is not offered Delete permanently', async ({
  browser,
}) => {
  const owner = await (await browser.newContext()).newPage()
  const editor = await (await browser.newContext()).newPage()
  await signUp(owner)
  const email = await signUp(editor)
  const universeId = await world(owner)
  const { projectId, entry } = await seed(owner, universeId, 1)
  const id = await entry('Corvin the Quiet')
  await invite(owner, editor, `/api/universes/${universeId}/invitations`, email, 3)

  await openQuestion(editor, `/app/universes/${universeId}/game-entities/${projectId}/${id}`)
  await expect(dialog(editor).getByTestId('confirm-dialog-confirm')).toHaveText('Move to Trash')
  await expect(dialog(editor).getByTestId('confirm-dialog-permanent')).toHaveCount(0)
  await owner.context().close()
  await editor.context().close()
})
