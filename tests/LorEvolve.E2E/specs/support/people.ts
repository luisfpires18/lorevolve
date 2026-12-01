import {
  expect,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";
import { PASSWORD, post, unique } from "./trash";

export const Role = { Owner: 0, Viewer: 1, Reviewer: 2, Editor: 3 } as const;

export interface Person {
  context: BrowserContext;
  page: Page;
  username: string;
  email: string;
}

/** A fresh browser with a signed-in account of its own, its address known to the test. */
export async function person(
  browser: Browser,
  prefix: string,
): Promise<Person> {
  const context = await browser.newContext();
  const page = await context.newPage();
  const username = unique(prefix);
  const email = `${username}@example.test`;
  await register(page, username, email);
  await page.waitForURL("/app");
  return { context, page, username, email };
}

export async function register(page: Page, username: string, email: string) {
  await page.goto("/register");
  await fillRegistration(page, username, email);
}

export async function fillRegistration(
  page: Page,
  username: string,
  email: string,
) {
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirm password").fill(PASSWORD);
  await page.getByRole("button", { name: "Create account" }).click();
}

export async function universe(page: Page, name = unique("Shared World ")) {
  const id = await post(page, "/api/universes", {
    name,
    description: null,
    accentColor: null,
  });
  return { id, name };
}

/** An invitation made and accepted through the API: the same routes the screens use. */
export async function share(
  owner: Page,
  universeId: string,
  member: Person,
  role: number,
) {
  const invitation = await invite(owner, universeId, member.email, role);
  const accepted = await member.page.request.post(
    `/api/invitations/claim/${encodeURIComponent(invitation.claimToken)}/accept`,
  );
  expect(accepted.ok()).toBe(true);
}

/** An invitation as the owner's API answers it: its id and the protected token its link carries. */
export async function invite(
  owner: Page,
  universeId: string,
  email: string,
  role: number,
) {
  const response = await owner.request.post(
    `/api/universes/${universeId}/invitations`,
    {
      data: { email, role },
    },
  );
  expect(response.ok()).toBe(true);
  return (await response.json()) as { id: string; claimToken: string };
}

export async function entry(page: Page, universeId: string, name: string) {
  const types = (await (
    await page.request.get(`/api/universes/${universeId}/entity-types`)
  ).json()) as {
    id: string;
    name: string;
  }[];
  return post(page, `/api/universes/${universeId}/entities`, {
    entityTypeId: types.find((type) => type.name === "Character")!.id,
    name,
    summary: "Written by the owner.",
    canonStatus: 2,
    aliases: [],
    tags: [],
    fields: [],
  });
}
