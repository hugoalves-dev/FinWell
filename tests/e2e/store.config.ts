import { defineConfig } from "@playwright/test";

/**
 * Generates the Google Play listing images (not part of the E2E suite):
 *   FINWELL_URL=http://localhost:5180 npx playwright test -c store.config.ts
 * Writes to web/android/fastlane/metadata/android/pt-BR/images.
 */
export default defineConfig({
  testDir: "./store",
  timeout: 120_000,
  workers: 1,
  reporter: [["list"]],
  use: {
    baseURL: process.env.FINWELL_URL ?? "http://localhost:5180",
    locale: "pt-BR",
    timezoneId: "America/Sao_Paulo",
    serviceWorkers: "block",
  },
});
