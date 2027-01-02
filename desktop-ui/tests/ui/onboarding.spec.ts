import { test, expect } from "@playwright/test";
import path from "node:path";

test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const completed = sessionStorage.getItem("onboarding-complete") === "true";
    const snapshot = { version: "1.9.0", onboardingRequired: !completed, homeVisible: true, hideDeviceStats: true,
      windowState: "Normal", activeSessionId: null, multiClientEnabled: false, canCreateClient: false, sessions: [],
      activeBot: { running: false, name: "Untitled", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: false, cell: "", pad: "", cells: [], pads: [] }, options: {} };
    const preferences = { InterfaceMode: 1, EnableMultiClient: false, UsePrereleaseUpdates: false, GameEngine: 0, RenderingProfile: 0 };
    const host = window as any;
    host.requests = [];
    host.failLoad = location.search.includes("load-failure");
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string; params: any }) => {
        host.requests.push(message);
        const reply = (result: unknown, error?: string) => queueMicrotask(() => listeners.forEach(listener => listener({ data:
          { protocol: message.protocol, id: message.id, ok: !error, result, error: error ? { code: "TEST", message: error } : undefined } })));
        let result: unknown = { accepted: true };
        if (message.method === "app.getBootstrap") result = structuredClone(snapshot);
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [], quickBotsLoading: false };
        if (message.method.startsWith("home.content.")) result = { operationId: "feed" };
        if (message.method === "workspace.operation") result = { complete: true, result: { releases: [], hasMore: false } };
        if (message.method === "settings.load") result = { preferences, bindings: [], currentVersion: "1.9.0", nativeRuffleAvailable: !location.search.includes("native-unavailable"), gameEngineAtStartup: 0 };
        if (message.method === "settings.onboarding.load") {
          if (host.failLoad) { reply(undefined, "Synthetic load failure"); return; }
          result = { preferences, nativeRuffleAvailable: !location.search.includes("native-unavailable") };
        }
        if (message.method === "settings.onboarding.complete") {
          if (host.failSave) { reply(undefined, "Synthetic save failure"); return; }
          snapshot.onboardingRequired = false;
          sessionStorage.setItem("onboarding-complete", "true");
          result = { saved: true, restartRequired: message.params.interfaceMode === 0 || message.params.gameEngine === 1 };
        }
        if (message.method === "settings.onboarding.reset") snapshot.onboardingRequired = true;
        if (message.method === "settings.onboarding.restart") result = { cancelled: true };
        reply(result);
      }
    };
    host.chrome = host.chrome ?? {};
    host.chrome.webview = channel;
  });
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.fulfill({ path: path.resolve("../app/Resources/Home/images", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});

async function review(page: import("@playwright/test").Page) {
  for (let index = 0; index < 4; index++) await page.getByRole("button", { name: "Continue", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Ready to make it yours?" })).toBeVisible();
}

for (const colorScheme of ["dark", "light"] as const) {
  test(`first open, warnings, draft choices and redo (${colorScheme})`, async ({ page }) => {
    const errors: string[] = [];
    page.on("pageerror", error => errors.push(error.message));
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await expect(page.getByRole("dialog")).toBeVisible();
    await expect(page.getByRole("radio", { name: /Modern UI/ })).toBeChecked();
    await expect(page.getByRole("button", { name: "Step 5: Review" })).toBeDisabled();
    await page.getByRole("button", { name: "Continue", exact: true }).click();
    await page.getByRole("switch", { name: "Enable multi-client mode" }).click();
    await page.getByRole("switch", { name: "Enable experimental updates" }).click();
    await page.getByRole("button", { name: "Continue", exact: true }).click();
    await page.getByRole("radio", { name: /Ruffle/ }).check();
    await expect(page.getByText(/Ruffle Beta is under active testing/)).toBeVisible();
    await page.getByRole("button", { name: "Continue", exact: true }).click();
    await page.getByRole("combobox", { name: /Flash rendering profile/ }).selectOption("2");
    await expect(page.getByText(/GPU presentation can cause/)).toBeVisible();
    await page.getByRole("button", { name: "Back", exact: true }).click();
    await expect(page.getByRole("radio", { name: /Ruffle/ })).toBeChecked();
    await page.getByRole("button", { name: "Continue", exact: true }).click();
    await page.getByRole("button", { name: "Continue", exact: true }).click();
    await expect(page.locator(".stepper__pane--leaving")).toHaveCount(0);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/onboarding-review-${colorScheme}.png` });
    expect(await page.evaluate(() => (window as any).requests.filter((r: any) => r.method === "settings.onboarding.complete"))).toHaveLength(0);
    await page.getByRole("button", { name: "Finish setup" }).click();
    await expect(page.getByText("A restart is required to apply your interface or game engine.")).toBeVisible();
    await page.getByRole("button", { name: "Continue for now" }).click();
    await expect(page.getByRole("dialog")).toHaveCount(0);
    const request = await page.evaluate(() => (window as any).requests.find((r: any) => r.method === "settings.onboarding.complete"));
    expect(request.params).toEqual({ interfaceMode: 1, enableMultiClient: true, usePrereleaseUpdates: true, gameEngine: 1, renderingProfile: 2 });
    await page.reload();
    await expect(page.getByRole("button", { name: "Open settings", exact: true })).toBeVisible();
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await page.getByRole("button", { name: "Open settings", exact: true }).click();
    await page.getByRole("button", { name: "Redo onboarding" }).click();
    await expect(page.getByRole("heading", { name: "Which interface feels right?" })).toBeVisible();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/onboarding-${colorScheme}.png` });
    expect(errors).toEqual([]);
  });
}

test("Legacy setup requires restart; failed saves remain retryable", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("radio", { name: /Legacy UI/ }).check();
  await review(page);
  await page.evaluate(() => { (window as any).failSave = true; });
  await page.getByRole("button", { name: "Finish setup" }).click();
  await expect(page.getByRole("alert")).toContainText("Synthetic save failure");
  await page.evaluate(() => { (window as any).failSave = false; });
  await page.getByRole("button", { name: "Finish setup" }).click();
  await expect(page.getByText("A restart is required to apply your interface or game engine.")).toBeVisible();
  await page.getByRole("button", { name: "Restart now" }).click();
  await expect(page.getByRole("alert")).toContainText("Restart cancelled");
  await page.getByRole("button", { name: "Continue for now" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
});

test("loading failures cannot save default choices and can be retried", async ({ page }) => {
  await page.goto("/?load-failure");
  await expect(page.getByRole("alert")).toContainText("Synthetic load failure");
  await expect(page.getByRole("button", { name: "Continue", exact: true })).toHaveCount(0);
  await page.evaluate(() => { (window as any).failLoad = false; });
  await page.getByRole("button", { name: "Reload settings" }).click();
  await expect(page.getByRole("radio", { name: /Modern UI/ })).toBeChecked();
});

test("unavailable native engines stay hidden during setup", async ({ page }) => {
  await page.goto("/?native-unavailable");
  await page.getByRole("button", { name: "Continue", exact: true }).click();
  await page.getByRole("button", { name: "Continue", exact: true }).click();
  await expect(page.getByRole("radio", { name: /Flash.ocx/ })).toBeVisible();
  await expect(page.getByRole("radio", { name: /Ruffle/ })).toHaveCount(0);
});
