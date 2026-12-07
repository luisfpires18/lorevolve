import { expect, test, type Page } from '@playwright/test'
import { png } from './support/png'
import { acceptConfirm, dismissConfirm } from './support/confirm'

/**
 * Issue #295: the Comic page and panel editor. A one-shot page with three panels: every script field saved and read
 * back after a reload, page and panel art added, and removing a panel's art keeps its script and shows the placeholder.
 * Issue #683: a panel card saves by Ctrl+S on its own, and a save over a newer one offers the saved version.
 * Issue #665: a panel card names a lore entry with the existing picker, and the link is still there after a reload.
 */

const PASSWORD = 'Test-password-123!'

function unique(prefix: string) {
  return `${prefix}${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`
}

async function signUp(page: Page) {
  const username = unique('comicpe')
  await page.goto('/register')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Email').fill(`${username}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD)
  await page.getByLabel('Confirm password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.waitForURL('/app')
}

async function api<T>(page: Page, method: 'GET' | 'POST', path: string, data?: unknown) {
  const response = await page.request.fetch(path, { method, data })
  expect(response.ok(), await response.text()).toBe(true)
  return (await response.json()) as T
}

function picture(name: string) {
  return {
    name,
    mimeType: 'image/png',
    buffer: png(320, 240, (x) => (x < 160 ? [200, 60, 40] : [40, 90, 200])),
  }
}

async function addArt(page: Page, nodeId: string, name: string) {
  await page.getByTestId(`field-image-${nodeId}-input`).setInputFiles(picture(name))
  const dialog = page.getByTestId('image-crop-dialog')
  await expect(dialog.getByTestId('image-crop-confirm')).toBeEnabled()
  await dialog.getByTestId('image-crop-confirm').click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByTestId(`field-image-${nodeId}-preview`)).toBeVisible()
}

const SCRIPT = ['visual', 'dialogue', 'caption', 'sfx', 'notes'] as const

/** A signed-in author's one-shot Comic with one page, and the way to open that page's drawer. */
async function comicWithPage(page: Page) {
  await signUp(page)
  const world = await api<{ id: string }>(page, 'POST', '/api/universes', {
    name: unique('Comicworld '),
    description: null,
  })
  const project = await api<{ id: string }>(page, 'POST', '/api/projects', {
    name: unique('Comic '),
    kind: 4,
    lifecycle: 0,
    subtype: null,
    summary: null,
    universeId: world.id,
    expectedVersion: null,
    format: 'one-shot',
  })
  const comicPage = await api<{ id: string }>(
    page,
    'POST',
    `/api/projects/${project.id}/structure`,
    {
      level: 'page',
      parentId: null,
    },
  )
  const openPage = async () => {
    await page.goto(`/app/universes/${world.id}/projects/${project.id}/structure`)
    await page.getByTestId(`project-node-open-${comicPage.id}`).click()
    await expect(page.getByTestId('comic-page-editor')).toBeVisible()
  }
  return { world, project, comicPage, openPage }
}

test('a page edits three panels, holds page and panel art, and keeps the script without art', async ({
  page,
}) => {
  const { project, comicPage, openPage } = await comicWithPage(page)
  const panels: string[] = []
  for (let index = 0; index < 3; index++) {
    panels.push(
      (
        await api<{ id: string }>(page, 'POST', `/api/projects/${project.id}/structure`, {
          level: 'panel',
          parentId: comicPage.id,
        })
      ).id,
    )
  }

  await openPage()
  for (const [index, id] of panels.entries()) {
    const card = page.getByTestId(`comic-panel-${id}`)
    for (const part of SCRIPT) {
      await card.getByTestId(`comic-panel-${id}-${part}`).fill(`${part} ${index}`)
    }
    await card.getByTestId(`comic-panel-${id}-save`).click()
    await expect(card.getByTestId(`comic-panel-${id}-status`)).toBeVisible()
    // The status is always there now, so also wait for the save to have landed.
    await expect(card.getByTestId(`comic-panel-${id}-status`)).toHaveAttribute(
      'data-state',
      /^(saved|clean)$/,
    )
    await expect(page.getByTestId(`comic-art-placeholder-${id}`)).toBeVisible()
  }

  await addArt(page, comicPage.id, 'page.png')
  await addArt(page, panels[0], 'panel.png')

  await page.reload()
  await openPage()
  for (const [index, id] of panels.entries()) {
    for (const part of SCRIPT) {
      await expect(page.getByTestId(`comic-panel-${id}-${part}`)).toHaveValue(`${part} ${index}`)
    }
  }
  await expect(page.getByTestId(`field-image-${comicPage.id}-preview`)).toBeVisible()
  await expect(page.getByTestId(`field-image-${panels[0]}-preview`)).toBeVisible()

  await page.getByTestId(`field-image-${panels[0]}-remove`).click()
  await acceptConfirm(page)
  await expect(page.getByTestId(`comic-art-placeholder-${panels[0]}`)).toBeVisible()

  await page.reload()
  await openPage()
  await expect(page.getByTestId(`comic-art-placeholder-${panels[0]}`)).toBeVisible()
  await expect(page.getByTestId(`comic-panel-${panels[0]}-dialogue`)).toHaveValue('dialogue 0')
})

test('a panel card names a lore entry with the picker and keeps it after a reload', async ({
  page,
}) => {
  const { world, project, comicPage, openPage } = await comicWithPage(page)
  const panel = await api<{ id: string }>(page, 'POST', `/api/projects/${project.id}/structure`, {
    level: 'panel',
    parentId: comicPage.id,
  })
  const types = await api<{ id: string; name: string }[]>(
    page,
    'GET',
    `/api/universes/${world.id}/entity-types`,
  )
  const hero = unique('Hero')
  await api(page, 'POST', `/api/universes/${world.id}/entities`, {
    entityTypeId: types.find((type) => type.name === 'Character')!.id,
    name: hero,
    summary: null,
    canonStatus: 0,
    aliases: null,
    tags: null,
    fields: null,
  })

  await openPage()
  const card = page.getByTestId(`comic-panel-${panel.id}`)
  await expect(card.getByTestId(`project-panel-shows-${panel.id}`)).toContainText(
    'Nothing from the lore',
  )
  await card.getByTestId(`project-panel-shows-change-${panel.id}`).click()
  const picker = card.getByTestId(`project-panel-shows-picker-${panel.id}`)
  // Opening moves focus into the picker; a choice returns it to the button.
  await expect(picker.getByTestId('picker-input')).toBeFocused()
  await picker.getByTestId('picker-input').fill(hero)
  await picker.getByTestId(`picker-option-${hero}`).click()
  await expect(card.getByTestId(`project-panel-shows-change-${panel.id}`)).toBeFocused()
  await expect(card.getByTestId(`project-panel-shows-${panel.id}`)).toContainText(hero)
  await card.getByTestId(`comic-panel-${panel.id}-save`).click()
  await expect(card.getByTestId(`comic-panel-${panel.id}-status`)).toBeVisible()
  await expect(card.getByTestId(`comic-panel-${panel.id}-status`)).toHaveAttribute(
    'data-state',
    /^(saved|clean)$/,
  )

  await page.reload()
  await openPage()
  await expect(page.getByTestId(`project-panel-shows-${panel.id}`)).toContainText(hero)
})

test('Ctrl+S saves only the focused panel card, and a stale card loads the saved one', async ({
  page,
}) => {
  const { project, comicPage, openPage } = await comicWithPage(page)
  const [first, second] = [
    await api<{ id: string }>(page, 'POST', `/api/projects/${project.id}/structure`, {
      level: 'panel',
      parentId: comicPage.id,
    }),
    await api<{ id: string }>(page, 'POST', `/api/projects/${project.id}/structure`, {
      level: 'panel',
      parentId: comicPage.id,
    }),
  ]
  await openPage()
  const status = (id: string) => page.getByTestId(`comic-panel-${id}-status`)
  const caption = (id: string) => page.getByTestId(`comic-panel-${id}-caption`)

  await caption(first.id).fill('first card')
  // The server trims: the card shows what was kept and is not left unsaved.
  await caption(second.id).fill('second card  ')
  await caption(second.id).press('Control+s')
  await expect(status(second.id)).toHaveAttribute('data-state', /^(saved|clean)$/)
  await expect(caption(second.id)).toHaveValue('second card')
  await expect(status(first.id)).toHaveAttribute('data-state', 'dirty')
  // An unsaved card still guards the drawer.
  await page.getByTestId('project-node-editor').getByRole('button', { name: 'Cancel' }).click()
  await dismissConfirm(page, 'Close without saving')

  // Someone else saves the first panel after this card read it.
  const url = `/api/projects/${project.id}/structure/${first.id}`
  const read = await api<{ version: number }>(page, 'GET', url)
  const elsewhere = await page.request.put(url, {
    data: { caption: 'saved elsewhere', expectedVersion: read.version },
  })
  expect(elsewhere.ok(), await elsewhere.text()).toBe(true)
  await page.getByTestId(`comic-panel-${first.id}-save`).click()
  await expect(page.getByTestId(`comic-panel-${first.id}-conflict`)).toBeVisible()
  await expect(caption(first.id)).toHaveValue('first card')
  await page.getByTestId(`comic-panel-${first.id}-load-saved`).click()
  await expect(caption(first.id)).toHaveValue('saved elsewhere')
  await expect(page.getByTestId(`comic-panel-${first.id}-conflict`)).toHaveCount(0)
})
