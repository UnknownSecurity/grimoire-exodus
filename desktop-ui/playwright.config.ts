import { defineConfig } from "@playwright/test";

export default defineConfig({
  testDir: "./tests/ui",
  outputDir: "../.tools/ui-validation-artifacts",
  workers: 1,
  timeout: 60000,
  expect: { timeout: 15000 },
  reporter: "list",
  use: { baseURL: "http://127.0.0.1:5174", browserName: "chromium", headless: true, reducedMotion: "reduce" },
  webServer: { command: process.env.GRIMOIRE_UI_USE_BUILD === "1"
    ? "npx vite preview --host 127.0.0.1 --port 5174 --strictPort"
    : "npm run dev -- --host 127.0.0.1 --port 5174 --strictPort", url: "http://127.0.0.1:5174", reuseExistingServer: false }
});
