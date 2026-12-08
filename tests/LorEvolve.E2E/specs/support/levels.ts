import { expect, type Page } from '@playwright/test'

/** On an open Levels page, adds a level and moves it to the top with its own Up buttons. */
export async function addTopLevel(page: Page, name: string) {
  await expect(page.getByTestId('level-row-0')).toBeVisible()
  const count = await page.locator('[data-testid^="level-row-"]').count()
  await page.getByTestId('level-add').click()
  await page.getByTestId(`level-name-${count}`).fill(name)
  for (let index = count; index > 0; index--) await page.getByTestId(`level-up-${index}`).click()
  await expect(page.getByTestId('level-name-0')).toHaveValue(name)
}

export async function saveLevels(page: Page) {
  await page.getByTestId('levels-save').click()
  await expect(page.getByTestId('levels-save')).toHaveAttribute('data-state', /saved|clean/)
}
