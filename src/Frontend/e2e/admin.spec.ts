import { expect, test } from "@playwright/test";

// The admin pages against the compose stack, where dave is in the directory's Portal Admins group.
//   COMPANY_SIGNIN=1 PORTAL_URL=https://portal.localhost:7000 npm run e2e
const password = process.env.PORTAL_PASSWORD ?? "Passw0rd!";

async function signIn(page: import("@playwright/test").Page, user: string) {
  await page.goto("/");
  await page.getByLabel(/user ?name/i).fill(user);
  await page.getByLabel(/password/i).fill(password);
  await page.getByRole("button", { name: /^sign in$/i }).click();
  await expect(page.getByTestId("user-name")).toBeVisible();
}

test.describe("administration", () => {
  test.skip(!process.env.COMPANY_SIGNIN, "needs the compose stack's directory");

  test("a portal admin renames a system, sees it in the menu, and puts it back", async ({ page }) => {
    await signIn(page, "dave");
    await page.getByTestId("admin-link").click();
    await expect(page.getByRole("heading", { name: "Administration" })).toBeVisible();

    const row = page.getByTestId("systems-table").locator("tr", { hasText: "System B" }).first();
    await row.getByRole("button", { name: "Edit" }).click();
    const editor = page.locator("tr.editing");
    await editor.getByLabel("Name").fill("System B (renamed)");
    await editor.getByRole("button", { name: "Save" }).click();
    await expect(page.locator(".sidebar a[data-system-id='system-b']")).toHaveText(/System B \(renamed\)/);

    await page.getByTestId("systems-table").locator("tr", { hasText: "System B (renamed)" }).getByRole("button", { name: "Edit" }).click();
    await page.locator("tr.editing").getByRole("button", { name: "Back to configured" }).click();
    await expect(page.locator(".sidebar a[data-system-id='system-b']")).toHaveText(/^\W*System B$/);

    // Audit events reach the central store through an outbox, so ask again until it is there.
    await page.getByRole("link", { name: "Activity" }).click();
    await expect(async () => {
      await page.getByRole("button", { name: "Filter" }).click();
      await expect(page.getByTestId("activity-table")).toContainText("system.settings_reset", { timeout: 1000 });
    }).toPass({ timeout: 20_000 });
  });

  test("a portal admin finds a person and sees how they sign in", async ({ page }) => {
    await signIn(page, "erin");          // so erin has an account
    await page.context().clearCookies();
    await signIn(page, "dave");
    await page.goto("/#/admin/people");
    await page.getByLabel("Search people").fill("erin");
    await page.getByRole("button", { name: "Search" }).click();
    await page.getByTestId("people-table").getByRole("button").first().click();
    const panel = page.getByTestId("account-panel");
    await expect(panel.getByRole("heading", { name: "Ways to sign in" })).toBeVisible();
    await expect(panel).toContainText("ldap");
    await expect(panel.getByLabel(/May sign in/)).toBeChecked();
  });

  test("people who are not admins get no administration link", async ({ page }) => {
    await signIn(page, "erin");
    await expect(page.getByTestId("admin-link")).toHaveCount(0);
  });
});
