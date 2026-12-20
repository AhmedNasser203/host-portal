import { expect, test, type Page } from "@playwright/test";

const password = process.env.PORTAL_PASSWORD ?? "Passw0rd!";

async function signIn(page: Page, user: string, hash = "") {
  await page.goto("/" + hash);
  await page.getByLabel(/user ?name/i).fill(user);
  await page.getByLabel(/password/i).fill(password);
  await page.getByRole("button", { name: /^sign in$/i }).click();
  await expect(page.getByTestId("user-name")).not.toHaveText("");
}

function watchErrors(page: Page) {
  const errors: string[] = [];
  page.on("console", (m) => { if (m.type() === "error") errors.push(m.text()); });
  page.on("pageerror", (e) => errors.push(e.message));
  return errors;
}

test("the shell mounts Leave requests as a federated module and shares Vue with it", async ({ page }) => {
  const errors = watchErrors(page);
  const requests: string[] = [];
  page.on("request", (r) => requests.push(new URL(r.url()).pathname));

  await signIn(page, "alice");
  await expect(page.getByTestId("user-name")).toHaveText("Alice Admin");
  await expect(page.locator(".sidebar a[data-system-id]")).toHaveText([/Leave requests/, /System A/, /System B/, /System C/]);

  await page.locator(".sidebar a[data-system-id]", { hasText: "Leave requests" }).click();
  await expect(page).toHaveURL(/#\/leave-requests$/);
  const remote = page.locator(".system.federated .remote-root");
  await expect(remote.getByRole("heading", { name: "Leave requests" })).toBeVisible();
  await expect(remote.getByTestId("balance")).toContainText("annual days left");
  await expect(page.locator(".content iframe")).toHaveCount(0);

  expect(requests).toContain("/systems/leave-requests/remoteEntry.js");
  // Vue comes from the shell: the remote's own copy (its "prebuild" chunk of vue) is never downloaded.
  expect(requests.filter((p) => p.startsWith("/systems/leave-requests/") && p.includes("__prebuild__vue__"))).toEqual([]);
  expect(errors).toEqual([]);
});

test("the module's tabs are part of the address, so back, forward and deep links work", async ({ page }) => {
  await signIn(page, "alice", "#/leave-requests");
  const remote = page.locator(".remote-root");
  await remote.getByRole("button", { name: /To approve/ }).click();
  await expect(page).toHaveURL(/#\/leave-requests\/approvals$/);
  await expect(remote.getByRole("heading", { name: "Waiting for a decision" })).toBeVisible();

  await page.goBack();
  await expect(page).toHaveURL(/#\/leave-requests$/);
  await expect(remote.getByRole("heading", { name: "Ask for leave" })).toBeVisible();

  await page.goto("/#/leave-requests/approvals");
  await expect(page.locator(".remote-root").getByRole("heading", { name: "Waiting for a decision" })).toBeVisible();
});

test("a request sent from the module shows the module's toast and the server's live notification", async ({ page }) => {
  await signIn(page, "alice", "#/leave-requests");
  const remote = page.locator(".remote-root");
  const form = remote.getByTestId("new-request");
  // A weekday far ahead, unique per run, so the request never overlaps an earlier one.
  const day = new Date(Date.UTC(2031, 0, 6 + (Date.now() % 300) * 7)).toISOString().slice(0, 10);
  await form.locator("select[name=type]").selectOption("Unpaid");
  await form.locator("input[name=from]").fill(day);
  await form.locator("input[name=to]").fill(day);
  await form.locator("input[name=reason]").fill("End-to-end check");
  await form.getByRole("button", { name: "Send request" }).click();

  await expect(page.locator(".toast", { hasText: "It is waiting for approval." })).toBeVisible();   // from the module
  await expect(page.locator(".toast", { hasText: "is waiting for approval" }).last()).toBeVisible(); // from SignalR
  await expect(page.getByTestId("bell-count")).toBeVisible();
  await expect(remote.getByTestId("mine-rows")).toContainText("End-to-end check");
});

test("the theme reaches the module and the iframes", async ({ page }) => {
  await signIn(page, "alice", "#/leave-requests");
  const html = page.locator("html");
  const before = await html.getAttribute("data-portal-theme");
  await page.getByRole("button", { name: "Switch theme" }).click();
  const after = before === "dark" ? "light" : "dark";
  await expect(html).toHaveAttribute("data-portal-theme", after);

  const card = page.locator(".remote-root").getByTestId("balance");
  const surface = await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue("--portal-surface").trim());
  const toRgb = (hex: string) => `rgb(${[1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16)).join(", ")})`;
  await expect(card).toHaveCSS("background-color", toRgb(surface));

  await page.locator(".sidebar a[data-system-id]", { hasText: "System B" }).click();
  const frame = page.frameLocator(".content iframe");
  await expect(frame.locator("html")).toHaveAttribute("data-portal-theme", after);
});

test("a legacy system in an iframe talks to the shell through the bridge", async ({ page }) => {
  const errors = watchErrors(page);
  await signIn(page, "alice", "#/system-b");
  const frame = page.frameLocator(".content iframe");
  await expect(frame.getByText("through the portal")).toBeVisible();
  // The frame was sized to its content.
  await expect(page.locator(".content iframe")).toHaveAttribute("style", /height: max\(100%, \d+px\)/);

  // A form post inside the legacy page reloads it; the bridge reconnects and its message becomes a toast in the shell.
  const archive = frame.getByRole("button", { name: "Archive" }).first();
  if (await archive.count()) {
    await archive.click();
    await expect(page.locator(".toast.success", { hasText: /^System B/ })).toBeVisible();
  }

  // A link inside the legacy page asks the shell to open another system.
  await frame.getByRole("link", { name: "Ask for leave" }).click();
  await expect(page).toHaveURL(/#\/leave-requests$/);
  await expect(page.locator(".remote-root").getByRole("heading", { name: "Leave requests" })).toBeVisible();
  expect(errors).toEqual([]);
});

test("systems without the bridge still open in an iframe", async ({ page }) => {
  await signIn(page, "alice", "#/system-a");
  await expect(page.frameLocator(".content iframe").getByRole("heading", { name: /System A/ })).toBeVisible();
});

test("a user only sees the systems they have a role for", async ({ page }) => {
  await signIn(page, "carol", "#/leave-requests");
  await expect(page.locator(".sidebar a[data-system-id]")).toHaveText([/System C/]);
  await expect(page.getByText("is not one of your systems")).toBeVisible();
});
