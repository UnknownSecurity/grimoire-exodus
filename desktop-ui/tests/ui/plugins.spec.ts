import { test, expect } from "@playwright/test";
import { readFileSync } from "node:fs";
import path from "node:path";

const monitorSource = readFileSync(path.resolve("../examples/plugins/BotRunMonitor.cs"), "utf8");

test.beforeEach(async ({ page }) => {
  await page.addInitScript((source) => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const state = { version: "1.9.0", homeVisible: true, hideDeviceStats: true, windowState: "Normal",
      activeSessionId: null, multiClientEnabled: false, canCreateClient: false, sessions: [],
      activeBot: { running: false, name: "", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: false, cell: "", pad: "", cells: [], pads: [] }, options: {} };
    const host = window as any;
    host.pluginRequests = [];
    let tested = false;
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string; params: Record<string, unknown> }) => {
        host.pluginRequests.push(message);
        let result: unknown = { accepted: true };
        let error: unknown;
        if (message.method === "app.getBootstrap") result = state;
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [] };
        if (message.method === "plugins.project") {
          if (host.failExample && message.params.example) error = { code: "TEST", message: "Example unavailable." };
          else result = message.params.example ? { name: "BotRunMonitor", source } : { name: "MyPlugin", source: "// Synthetic starter\npublic class Preview { }" };
        }
        if (message.method === "plugins.status") result = { state: tested ? "Completed" : "Idle", output: tested ? ["Monitor assertions passed.", "Self-test passed."] : [] };
        if (message.method === "plugins.check") result = { operationId: "check" };
        if (message.method === "workspace.operation") result = { complete: true, result: { diagnostics: [], releases: [] } };
        if (message.method === "plugins.compile") result = { buildId: "synthetic-build" };
        if (message.method === "plugins.buildStatus") result = { complete: true, success: true, diagnostics: [] };
        if (message.method === "plugins.test") { tested = true; result = { runId: "synthetic-run" }; }
        queueMicrotask(() => listeners.forEach(listener => listener({ data: {
          protocol: message.protocol, id: message.id, ok: !error, result, error
        } })));
      }
    };
    host.chrome = host.chrome ?? {}; host.chrome.webview = channel;
  }, monitorSource);
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.fulfill({ path: path.resolve("../app/Resources/Home/images", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`Studio monitor example and simulated test at 960x620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Plugins", exact: true }).click();
    await expect(page.getByRole("heading", { name: "Plugin Studio SDK 1.1" })).toBeVisible();
    await page.getByRole("button", { name: "Project files and exports", exact: true }).click();
    const example = page.getByRole("button", { name: "Bot Run Monitor example", exact: true });
    await expect(example).toBeInViewport();
    await example.click();
    await expect(page.getByRole("textbox", { name: "Plugin project name" })).toHaveValue("BotRunMonitor");
    await expect(page.locator(".studio-notice")).toContainText("Bot Run Monitor example opened");
    await expect(page.locator(".monaco-editor .view-lines")).toContainText("BotRunMonitor");
    await page.getByRole("button", { name: "Test", exact: true }).click();
    await expect(page.getByRole("button", { name: /Problems \(/ })).toHaveAttribute("aria-expanded", "true");
    await expect(page.locator(".studio-output pre")).toContainText("Self-test passed.");
    expect(await page.evaluate(() => (window as any).pluginRequests.some((request: any) => request.method === "plugins.run"))).toBe(false);
    expect(await page.locator(".plugin-studio").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/plugin-monitor-${colorScheme}.png` });

    const input = page.locator(".monaco-editor textarea.inputarea");
    await input.press("Control+End"); await input.press("Enter"); await input.pressSequentially("// unsaved edit");
    await page.getByRole("button", { name: "Project files and exports", exact: true }).click();
    await example.click();
    await expect(page.locator(".studio-notice")).toContainText("Save this draft");
    expect(await page.evaluate(() => (window as any).pluginRequests.filter((request: any) => request.method === "plugins.project" && request.params.example).length)).toBe(1);
  });
}

test("Studio keeps the current project when loading the example fails", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Plugins", exact: true }).click();
  await expect(page.locator(".monaco-editor .view-lines")).toContainText("Synthetic starter");
  await page.evaluate(() => { (window as any).failExample = true; });
  await page.getByRole("button", { name: "Project files and exports", exact: true }).click();
  await page.getByRole("button", { name: "Bot Run Monitor example", exact: true }).click();
  await expect(page.locator(".studio-notice")).toHaveText("Example unavailable.");
  await expect(page.getByRole("textbox", { name: "Plugin project name" })).toHaveValue("MyPlugin");
  await expect(page.locator(".monaco-editor .view-lines")).toContainText("Synthetic starter");
});
