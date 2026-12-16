import { expect, test } from "@playwright/test";

// Company sign-in against the compose stack, which runs a demo directory (OpenLDAP) and a demo partner provider.
//   COMPANY_SIGNIN=1 PORTAL_URL=https://portal.localhost:7000 npm run e2e
const password = process.env.PORTAL_PASSWORD ?? "Passw0rd!";
const identityUrl = process.env.IDENTITY_URL ?? "https://identity.localhost:7001";

test.describe("company sign-in", () => {
  test.skip(!process.env.COMPANY_SIGNIN, "needs the compose stack's directory and partner provider");

  test("staff sign in with their directory account and get roles from their groups", async ({ page }) => {
    await page.goto("/");
    await expect(page.getByRole("heading", { name: "Company account" })).toBeVisible();
    await page.getByLabel(/user ?name/i).fill("dave");
    await page.getByLabel(/password/i).fill(password);
    await page.getByRole("button", { name: /^sign in$/i }).click();

    await expect(page.getByTestId("user-name")).toHaveText("Dave Director");
    // Staff and Portal Admins groups: the systems for staff are there; System C is not.
    await expect(page.locator(".sidebar a[data-system-id]")).toHaveText([/Leave requests/, /System A/, /System B/]);
  });

  test("a wrong directory password is refused", async ({ page }) => {
    await page.goto("/");
    await page.getByLabel(/user ?name/i).fill("erin");
    await page.getByLabel(/password/i).fill("not-the-password");
    await page.getByRole("button", { name: /^sign in$/i }).click();
    await expect(page.getByText("The user name or password is not right.")).toBeVisible();
  });

  test("a partner signs in with their own provider, starts an account, and sees it on the account page", async ({ page }) => {
    await page.goto("/");
    await page.getByRole("button", { name: "Sign in with Partner sign-in" }).click();
    await expect(page.getByRole("heading", { name: /Partner sign-in/ })).toBeVisible();
    await page.getByRole("button", { name: /Sign in as Sam Supplier/ }).click();

    // The first time, the person chooses; next time they go straight in.
    if (await page.getByRole("heading", { name: "First time here?" }).isVisible()) {
      await page.getByRole("button", { name: "Continue as a new user" }).click();
    }
    await expect(page.getByTestId("user-name")).toHaveText("Sam Supplier");

    await page.getByRole("link", { name: "Sign-in methods" }).click();
    await expect(page).toHaveURL(`${identityUrl}/account/links`);
    await expect(page.getByRole("heading", { name: "How you sign in" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "Partner sign-in" })).toBeVisible();
  });
});
