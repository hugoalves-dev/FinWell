import { defineConfig, devices } from "@playwright/test";

/**
 * Runs against a FinWell server in Development auth mode (each test uses its own identity via X-Dev-User).
 *   FINWELL_URL=http://localhost:5180 npx playwright test
 */
export default defineConfig({
  testDir: "./specs",
  timeout: 60_000,
  fullyParallel: true,
  retries: process.env.CI ? 1 : 0,
  reporter: [["list"], ["html", { open: "never" }]],
  use: {
    baseURL: process.env.FINWELL_URL ?? "http://localhost:5180",
    locale: "pt-BR",
    timezoneId: "America/Sao_Paulo",
    trace: "retain-on-failure",
    // Per-test identities travel as headers; the service worker would bypass them.
    serviceWorkers: "block",
  },
  projects: [
    { name: "desktop", use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 860 } }, grepInvert: /@mobile/ },
    { name: "mobile", use: { ...devices["Pixel 7"] }, grep: /@mobile/ },
  ],
});
