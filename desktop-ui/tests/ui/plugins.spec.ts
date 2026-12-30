import { test, expect } from "@playwright/test";
import { readFileSync } from "node:fs";
import path from "node:path";

const monitorSource = readFileSync(path.resolve("../examples/plugins/BotRunMonitor.cs"), "utf8");
const examples = { BotRunMonitor: monitorSource };

async function pluginManagerEntry(page: import("@playwright/test").Page) {
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Plugins", exact: true }).click();
  return page.getByRole("navigation", { name: "Plugins actions" }).getByRole("button", { name: "Plugin Manager", exact: true });
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript((sources) => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const state: any = { version: "1.10.0", homeVisible: true, hideDeviceStats: true, windowState: "Normal",
      activeSessionId: "11111111-1111-4111-8111-111111111111", multiClientEnabled: true, canCreateClient: false,
      sessions: [
        { id: "11111111-1111-4111-8111-111111111111", title: "Synthetic client A", isActive: true, state: "Ready", engine: "FlashActiveX" },
        { id: "22222222-2222-4222-8222-222222222222", title: "Synthetic client B", isActive: false, state: "Ready", engine: "FlashActiveX" }
      ],
      activeBot: { running: false, name: "", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: false, cell: "", pad: "", cells: [], pads: [] }, options: {} };
    const host = window as any;
    host.pluginRequests = [];
    const plugins: any[] = [
      { id: "official-mcp", name: "Official MCP", official: true, description: "Connect an AI client to 30 SDK tools.", author: "Grimoire Exodus", available: true, loaded: false, state: "Not loaded", sessionId: null },
      { id: "official-control-center", name: "Control Center", official: true, description: "Control options, map travel, combat and bank loading.", author: "Grimoire Exodus", available: true, loaded: false, state: "Not loaded", sessionId: null }
    ];
    let sequence = 0;
    const publish = () => listeners.forEach(listener => listener({ data: { protocol: "1.0", event: "app.stateChanged", sequence: ++sequence, payload: structuredClone(state) } }));
    host.setPluginClients = () => { state.sessions = []; state.activeSessionId = null; publish(); };
    host.openNativePluginManager = () => { state.workspace = "plugin-manager"; state.homeVisible = true; publish(); };
    host.setMissingPlugin = () => { plugins[0].available = false; };

    let tested = false;
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string; params: Record<string, unknown> }) => {
        host.pluginRequests.push(message);
        let result: unknown = { accepted: true };
        let error: unknown;
        if (message.method === "app.getBootstrap") result = state;
        if (message.method === "workspace.open") { state.workspace = message.params.workspace; state.homeVisible = true; publish(); }
        if (message.method === "navigation.client" || message.method === "navigation.home") { state.workspace = null; state.homeVisible = message.method.endsWith("home"); publish(); }
        if (message.method === "plugins.manager.state") {
          if (host.failManager) error = { code: "TEST", message: "Catalog unavailable." };
          else result = { plugins: structuredClone(plugins) };
        }
        if (message.method === "plugins.manager.browse") {
          if (host.cancelBrowse) result = { cancelled: true };
          else {
            if (plugins.length === 2) plugins.push({ id: "custom", name: "Synthetic library", description: "", author: "", official: false, available: true, loaded: false, state: "Not loaded", sessionId: null });
            result = { plugins: structuredClone(plugins) };
          }
        }
        if (message.method === "plugins.manager.load" || message.method === "plugins.manager.unload") {
          if (host.failLoad) error = { code: "TEST", message: "Plugin could not load." };
          else {
            const plugin = plugins.find(plugin => plugin.id === message.params.pluginId);
            plugin.loaded = message.method.endsWith(".load");
            plugin.state = plugin.loaded ? "Running" : "Not loaded";
            plugin.sessionId = plugin.loaded ? message.params.sessionId : null;
            result = { plugins: structuredClone(plugins) };
          }
        }
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [] };
        if (message.method === "plugins.project") {
          if (host.failExample && message.params.example) error = { code: "TEST", message: "Example unavailable." };
          else result = message.params.example ? { name: message.params.example, source: sources[message.params.example as keyof typeof sources] } : { name: "MyPlugin", source: "// Synthetic starter\npublic class Preview { }" };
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
  }, examples);
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.fulfill({ path: path.resolve("../app/Resources/Home/images", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`Plugin Manager drawer and official loading at 960x620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    const entry = await pluginManagerEntry(page);
    await entry.click();
    const dialog = page.getByRole("dialog", { name: "Plugin Manager", exact: true });
    await expect(dialog).toBeVisible();
    await expect(page.getByRole("button", { name: "Load Official MCP", exact: true })).toBeEnabled();
    await page.getByRole("combobox", { name: "Plugin client" }).selectOption("22222222-2222-4222-8222-222222222222");
    await page.getByRole("button", { name: "Load Official MCP", exact: true }).click();
    await expect(dialog.getByText("Bound to Synthetic client B", { exact: true })).toBeVisible();
    expect(await page.evaluate(() => (window as any).pluginRequests.filter((r: any) => r.method === "plugins.manager.load").map((r: any) => r.params)))
      .toEqual([{ pluginId: "official-mcp", sessionId: "22222222-2222-4222-8222-222222222222" }]);
    await page.getByRole("button", { name: "Load Control Center", exact: true }).click();
    await expect(dialog.getByText("Bound to Synthetic client B", { exact: true })).toHaveCount(2);
    await expect(dialog).not.toContainText(/example/i);
    expect(await dialog.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/plugin-manager-${colorScheme}.png` });
    await page.getByRole("button", { name: "Unload Official MCP", exact: true }).click();
    await expect(page.getByRole("button", { name: "Load Official MCP", exact: true })).toBeEnabled();
    await page.keyboard.press("Escape");
    await expect(dialog).toHaveCount(0);
    await expect(entry).toBeFocused();
    expect(await page.evaluate(() => (window as any).pluginRequests.filter((r: any) => r.method === "workspace.open" && r.params.workspace === "plugin-manager").length)).toBe(1);
  });
  test(`Studio monitor example and simulated test at 960x620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Plugins", exact: true }).click();
    await expect(page.getByRole("heading", { name: "Plugin Studio SDK 1.2" })).toBeVisible();
    await page.getByRole("button", { name: "Project files and exports", exact: true }).click();
    await expect(page.getByRole("button", { name: /Official MCP|Official Control Center|Control Center example/ })).toHaveCount(0);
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


test("Manager supports native menu opening, trusted browsing, cancellation and recoverable errors", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator("footer").getByRole("button", { name: "Open plugins", exact: true })).toHaveCount(0);
  await page.evaluate(() => (window as any).openNativePluginManager());
  const dialog = page.getByRole("dialog", { name: "Plugin Manager", exact: true });
  await expect(dialog).toBeVisible();
  await page.evaluate(() => { (window as any).cancelBrowse = true; });
  await dialog.getByRole("button", { name: "Browse DLL", exact: true }).click();
  await expect(dialog.getByText("No custom DLLs selected.", { exact: false })).toBeVisible();
  await page.evaluate(() => { (window as any).cancelBrowse = false; });
  await dialog.getByRole("button", { name: "Browse DLL", exact: true }).click();
  await expect(dialog.getByRole("heading", { name: "Synthetic library" })).toBeVisible();
  await page.evaluate(() => { (window as any).failLoad = true; });
  await dialog.getByRole("button", { name: "Load Synthetic library", exact: true }).click();
  await expect(dialog.getByRole("alert")).toContainText("Plugin could not load.");
  await page.evaluate(() => { (window as any).failLoad = false; });
  await dialog.getByRole("button", { name: "Load Synthetic library", exact: true }).click();
  await expect(dialog.getByRole("button", { name: "Unload Synthetic library", exact: true })).toBeEnabled();
  await dialog.getByRole("button", { name: "Close Plugin Manager" }).click();
  await expect(dialog).toHaveCount(0);
});

test("Manager disables missing bundles and closed clients, and retries initial failure", async ({ page }) => {
  await page.goto("/");
  await page.evaluate(() => { (window as any).failManager = true; (window as any).setMissingPlugin(); });
  await (await pluginManagerEntry(page)).click();
  const dialog = page.getByRole("dialog", { name: "Plugin Manager", exact: true });
  await expect(dialog.getByRole("alert")).toContainText("Catalog unavailable.");
  await page.evaluate(() => { (window as any).failManager = false; });
  await dialog.getByRole("button", { name: "Retry", exact: true }).click();
  await expect(dialog.getByRole("button", { name: "Load Official MCP", exact: true })).toBeDisabled();
  await expect(dialog.getByText("Bundled DLL missing.", { exact: false })).toBeVisible();
  await expect(dialog.getByRole("button", { name: "Load Control Center", exact: true })).toBeEnabled();
  await page.evaluate(() => (window as any).setPluginClients());
  await expect(dialog.getByRole("button", { name: "Load Control Center", exact: true })).toBeDisabled();
  await expect(dialog.getByText("Choose a client to load this plugin.", { exact: true })).toBeVisible();
  await dialog.getByRole("button", { name: "Close Plugin Manager" }).focus();
  await page.keyboard.press("Shift+Tab");
  expect(await page.evaluate(() => document.activeElement?.closest('[role="dialog"]') !== null)).toBe(true);
});
