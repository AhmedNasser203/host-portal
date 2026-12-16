import { defineConfig } from "@playwright/test";

// End-to-end checks against a running portal (all six apps). Start them first, then:
//   PORTAL_URL=https://localhost:7000 npm run e2e
// CHROMIUM_PATH points at a Chromium binary when Playwright's own browsers are not installed.
export default defineConfig({
  testDir: "e2e",
  timeout: 60_000,
  workers: 1,
  reporter: [["list"]],
  use: {
    baseURL: process.env.PORTAL_URL ?? "https://localhost:7000",
    ignoreHTTPSErrors: true,
    launchOptions: process.env.CHROMIUM_PATH
      ? { executablePath: process.env.CHROMIUM_PATH, args: (process.env.CHROMIUM_ARGS ?? "").split(" ").filter(Boolean) }
      : {},
  },
});
