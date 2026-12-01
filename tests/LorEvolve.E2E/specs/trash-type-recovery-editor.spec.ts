import { expect, test } from '@playwright/test'
import { person, Role, share, universe } from './support/people'
import { post } from './support/trash'

/** #610 (child #639): someone who cannot publish recovers a selected entry of a deleted type, privately. */
test.describe('an Editor recovers from the Trash', () => {
  test('an entry whose type was deleted is recovered without the publication question, and comes back private', async ({
    browser,
  }) => {
    const owner = await person(browser, 'recoverowner')
    const editor = await person(browser, 'recovereditor')
    const world = await universe(owner.page)
    await share(owner.page, world.id, editor, Role.Editor)
    const u = `/api/universes/${world.id}`
    const vessel = await post(owner.page, `${u}/entity-types`, {
      name: 'Vessel',
      description: null,
      icon: null,
      accentColor: null,
      displayOrder: null,
    })
    const selected = await post(owner.page, `${u}/entities`, {
      entityTypeId: vessel,
      name: 'Selected Wren',
      summary: null,
      canonStatus: 2,
      aliases: [],
      tags: [],
      fields: [],
    })
    expect((await owner.page.request.post(`${u}/entities/${selected}/publish`)).ok()).toBe(true)
    expect((await owner.page.request.delete(`${u}/entities/${selected}`)).status()).toBe(204)
    expect((await owner.page.request.delete(`${u}/entity-types/${vessel}`)).ok()).toBe(true)

    await editor.page.goto(`/app/universes/${world.id}/trash`)
    await editor.page.getByTestId('restore-Selected Wren').click()
    // No publication question for someone who cannot publish: the recovery drawer opens at once.
    await expect(editor.page.getByTestId('trash-publication-confirm')).toHaveCount(0)
    const drawer = editor.page.getByTestId('type-recovery')
    await drawer.getByTestId('type-recovery-type').selectOption({ label: 'Character' })
    await drawer.getByTestId('type-recovery-restore').click()
    await expect(drawer).toHaveCount(0)
    await expect(editor.page.getByTestId('trash-message')).toContainText('restored privately')
    const state = (await (
      await owner.page.request.get(`${u}/entities/${selected}/publication`)
    ).json()) as { visibility: number }
    expect(state.visibility).toBe(0)

    await owner.context.close()
    await editor.context.close()
  })
})
