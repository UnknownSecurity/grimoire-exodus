import { test, expect } from "@playwright/test";
import path from "node:path";

test.beforeEach(async ({ page }) => {
  // Synthetic host data only; these tests never attach to a native client.
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const snapshot = { version: "1.9.0", homeVisible: true, hideDeviceStats: true,
      windowState: "Normal", activeSessionId: null, multiClientEnabled: false, canCreateClient: false, sessions: [],
      activeBot: { running: false, name: "Untitled Bot", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: false, cell: "", pad: "", cells: [], pads: [] }, options: {} };
    const release = { id: "preview", tag: "v1.9.0", name: "Grimoire Exodus v1.9.0", prerelease: true,
      publishedAt: "2026-12-21T00:00:00Z", url: "https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/v1.9.0",
      body: "# Release highlights\n\n## Plugins\n\n- **Plugin Studio** with `SDK 1.0`\n- Rendered release descriptions\n\n> Pre-release build\n\n| Feature | Status |\n| --- | --- |\n| Studio | Ready |\n\n```csharp\nawait Context.DelayAsync(1000, token);\n```\n\n[Full changelog](https://github.com/UnknownSecurity/grimoire-exodus/compare/v1.8.0...v1.9.0)" };
    const preferences = { InterfaceMode: 1, SkipHomePage: false, HideDeviceStats: false, ConfirmOnClose: true,
      MinimizeToTray: false, EnableMultiClient: false, AllowUnlimitedClients: false, UsePrereleaseUpdates: false,
      GameEngine: 0, RenderingProfile: 0, RenderQuality: 0, UseActiveClientFrameRate: false,
      RuffleRenderer: 0, RuffleQuality: 0,
      ActiveClientFramesPerSecond: 60, ThrottleInactiveClients: false, InactiveClientFramesPerSecond: 15 };
    const testHost = window as unknown as { nativeRequests: { method: string; params: Record<string, unknown> }[];
      completeSettingsSave?: (outcome?: string) => void; savedPreferences?: unknown; activateNativeClient?: () => void; rejectNativeTooltip?: boolean };
    testHost.nativeRequests = [];
    testHost.activateNativeClient = () => {
      const id = 'ab232874-66b5-4d8b-b354-26e9c1a9424a';
      Object.assign(snapshot, { nativeTooltips: true, homeVisible: false, activeSessionId: id,
        sessions: [{ id, title: 'Preview client', engine: 'FlashActiveX', isActive: true, isLoggedIn: false, state: 'Ready', loadProgress: 100, botRunning: false, botName: '', botIndex: 0, commandCount: 0, ping: null }] });
      listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: 1, payload: structuredClone(snapshot) } }));
    };
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string; params: Record<string, unknown> }) => {
        testHost.nativeRequests.push({ method: message.method, params: message.params });
        const reply = (result: unknown, error?: string) => listeners.forEach(listener => listener({ data:
          { protocol: message.protocol, id: message.id, ok: !error, result, error: error ? { code: "TEST", message: error } : undefined } }));
        let result: unknown = { accepted: true };
        if (message.method === 'ui.tooltip.show') {
          if (testHost.rejectNativeTooltip) { queueMicrotask(() => reply(undefined, 'Preview native tooltip failure')); return; }
          result = { shown: true };
        }
        if (message.method === "app.getBootstrap") result = snapshot;
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [], quickBotsLoading: false };
        if (message.method === "home.content.releases") result = { operationId: "releases" };
        if (message.method === "plugins.project") result = { name: "MyPlugin", source: "public class Preview { }" };
        if (message.method === "plugins.status") result = { state: "Idle", output: [] };
        if (message.method === "plugins.check") result = { operationId: "check" };
        if (message.method === "settings.load") result = { preferences, bindings: [], currentVersion: "1.9.0" };
        if (message.method === "settings.save") {
          testHost.savedPreferences = message.params.preferences;
          testHost.completeSettingsSave = (outcome = "done") => {
            if (outcome === "failed") reply(undefined, "Preview save failed.");
            else if (outcome === "cancelled") reply({ cancelled: true });
            else reply({ saved: true, message: "Settings saved." });
          };
          return;
        }
        if (message.method === "workspace.operation") result = { complete: true, result: message.params.operationId === "check"
          ? { diagnostics: [] } : { releases: [release], source: "https://github.com/UnknownSecurity/grimoire-exodus/releases", fetchedAt: "2026-12-21T00:00:00Z", hasMore: false } };
        queueMicrotask(() => reply(result));
      }
    };
    const browserWindow = window as unknown as { chrome?: { webview?: typeof channel } };
    browserWindow.chrome = browserWindow.chrome ?? {};
    browserWindow.chrome.webview = channel;
  });
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.fulfill({ path: path.resolve("../app/Resources/Home/images", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});

for (const width of [960, 1130]) {
  test(`carousel controls stay below every action at ${width}×620`, async ({ page }) => {
    await page.setViewportSize({ width, height: 620 });
    await page.goto("/");
    await expect(page.getByText("v1.9.0", { exact: true })).toBeVisible();
    for (const label of ["Show 1.9.0", "Show Plugin SDK 1.0", "Show Official Artix calendar"]) {
      await page.getByRole("button", { name: label, exact: true }).click();
      const action = await page.locator(".news-carousel .hero-actions").boundingBox();
      const controls = await page.locator(".carousel-controls").boundingBox();
      const hero = await page.locator(".news-carousel").boundingBox();
      expect(action).not.toBeNull(); expect(controls).not.toBeNull(); expect(hero).not.toBeNull();
      expect(controls!.y).toBeGreaterThanOrEqual(action!.y + action!.height + 12);
      expect(controls!.y + controls!.height).toBeLessThanOrEqual(hero!.y + hero!.height);
    }
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/carousel-${width}.png` });
  });

  test(`release Markdown is readable at ${width}×620`, async ({ page }) => {
    await page.setViewportSize({ width, height: 620 });
    await page.goto("/");
    await expect(page.getByText("v1.9.0", { exact: true })).toBeVisible();
    await page.getByRole("button", { name: /^Releases(?: |$)/ }).click();
    const description = page.locator(".release-description");
    await expect(description.getByRole("heading", { name: "Release highlights", level: 1 })).toBeVisible();
    await expect(description.getByRole("heading", { name: "Plugins", level: 2 })).toBeVisible();
    await expect(description.locator("strong")).toHaveText("Plugin Studio");
    await expect(description.getByRole("table")).toBeVisible();
    await expect(description.locator("pre code")).toContainText("await Context.DelayAsync");
    await expect(description.getByRole("link", { name: "Full changelog" })).toHaveAttribute("href", /\/compare\//);
    expect(await page.locator(".home-workspace").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/releases-${width}.png` });
  });

  test(`settings switches preserve keyboard, dependencies and saving at ${width}×620`, async ({ page }) => {
    await page.setViewportSize({ width, height: 620 });
    await page.goto("/");
    await page.getByRole("button", { name: "Open settings", exact: true }).click();
    const hideStats = page.getByRole("switch", { name: "Hide device stats", exact: true });
    await expect(hideStats).not.toBeChecked();
    await hideStats.focus(); await hideStats.press("Space");
    await expect(hideStats).toBeChecked();
    await page.getByText("Minimize to tray", { exact: true }).click();
    await expect(page.getByRole("switch", { name: "Minimize to tray", exact: true })).toBeChecked();
    const multi = page.getByRole("switch", { name: "Enable multi-client mode", exact: true });
    await multi.click();
    await page.getByRole("button", { name: "Advanced", exact: true }).click();
    const unlimited = page.getByRole("switch", { name: "Remove the six-client safety limit", exact: true });
    await expect(unlimited).toBeEnabled(); await unlimited.click(); await expect(unlimited).toBeChecked();
    await page.getByRole("button", { name: "General", exact: true }).click();
    await multi.click();
    await page.getByRole("button", { name: "Advanced", exact: true }).click();
    await expect(unlimited).not.toBeChecked(); await expect(unlimited).toBeDisabled();
    await page.getByRole("button", { name: "General", exact: true }).click();
    expect(await page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === "settings.save").length)).toBe(0);
    const save = page.getByRole("button", { name: "Save settings", exact: true });
    await save.click();
    await expect(save).toBeDisabled(); await expect(hideStats).toBeDisabled();
    await hideStats.click({ force: true }); await expect(hideStats).toBeChecked();
    await expect(page.locator(".modern-settings .status-mark")).toHaveAttribute("data-status", "running");
    const saved = await page.evaluate(() => (window as any).savedPreferences);
    expect(saved).toMatchObject({ HideDeviceStats: true, MinimizeToTray: true, EnableMultiClient: false, AllowUnlimitedClients: false });
    await page.evaluate(() => (window as any).completeSettingsSave());
    await expect(page.getByRole("status")).toContainText("Settings saved.");
    await expect(save).toBeEnabled();
    expect(await page.locator(".modern-settings").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/settings-${width}.png` });
  });

  test(`navigation hints support keyboard and Escape at ${width}×620`, async ({ page }) => {
    await page.setViewportSize({ width, height: 620 }); await page.goto("/");
    const tools = page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Tools", exact: true });
    await tools.focus(); await tools.press("Tab");
    const tooltip = page.getByRole("tooltip");
    await expect(tooltip).toHaveText("Packets");
    await expect(tooltip.locator('.wt-pop')).toHaveCSS('background-color', 'rgb(24, 27, 32)');
    await expect(tooltip.locator('.wt-pop')).toHaveCSS('color', 'rgb(244, 241, 251)');
    const bounds = await tooltip.boundingBox();
    expect(bounds).not.toBeNull(); expect(bounds!.x).toBeGreaterThanOrEqual(0); expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(width);
    await page.keyboard.press("Escape"); await expect(tooltip).toBeHidden();
    expect(await page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === "tools.open").length)).toBe(0);
  });

  test(`active native game uses a tooltip popup at ${width}×620`, async ({ page }) => {
    await page.setViewportSize({ width, height: 620 }); await page.goto('/');
    await expect(page.getByText('v1.9.0', { exact: true })).toBeVisible();
    await page.evaluate(() => (window as any).activateNativeClient());
    const tools = page.getByRole('navigation', { name: 'Main navigation' }).getByRole('button', { name: 'Tools', exact: true });
    await tools.focus(); await tools.press('Tab');
    const tooltip = page.getByRole('tooltip'); await expect(tooltip).toHaveText('Packets');
    await expect(tooltip).toHaveAttribute('data-native', ''); await expect(tooltip).toHaveCSS('opacity', '0');
    await expect.poll(() => page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.show').length)).toBeGreaterThan(0);
    const request = await page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.show').at(-1).params);
    expect(request.text).toBe('Packets'); expect(request.viewportWidth).toBe(width);
    expect(request.x).toBeGreaterThanOrEqual(0); expect(request.y).toBeGreaterThanOrEqual(0);
    expect(request.x + request.width).toBeLessThanOrEqual(width);
    await page.keyboard.press('Escape'); await expect(tooltip).toBeHidden();
    await expect.poll(() => page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.hide').length)).toBeGreaterThan(0);
  });
}

test('native tooltip failure falls back to the themed HTML tooltip', async ({ page }) => {
  await page.goto('/'); await expect(page.getByText('v1.9.0', { exact: true })).toBeVisible();
  await page.evaluate(() => { (window as any).rejectNativeTooltip = true; (window as any).activateNativeClient(); });
  const tools = page.getByRole('navigation', { name: 'Main navigation' }).getByRole('button', { name: 'Tools', exact: true });
  await tools.focus(); await tools.press('Tab');
  const tooltip = page.getByRole('tooltip'); await expect(tooltip).toHaveText('Packets');
  await expect.poll(() => page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.show').length)).toBeGreaterThan(0);
  await expect(tooltip).not.toHaveAttribute('data-native'); await expect(tooltip).toHaveCSS('opacity', '1');
  await expect(tooltip.locator('.wt-pop')).toHaveCSS('background-color', 'rgb(24, 27, 32)');
  await page.evaluate(() => window.dispatchEvent(new Event('blur'))); await expect(tooltip).toBeHidden();
});

for (const outcome of ["failed", "cancelled"]) {
  test(`settings ${outcome} feedback preserves unsaved values`, async ({ page }) => {
    await page.goto("/"); await page.getByRole("button", { name: "Open settings", exact: true }).click();
    const toggle = page.getByRole("switch", { name: "Hide device stats", exact: true }); await toggle.click();
    await page.getByRole("button", { name: "Save settings", exact: true }).click();
    await page.evaluate(value => (window as any).completeSettingsSave(value), outcome);
    await expect(page.locator(".modern-settings .status-mark")).toHaveAttribute("data-status", outcome);
    await expect(toggle).toBeChecked(); await expect(toggle).toBeEnabled();
    await expect(page.getByText("You have unsaved changes.", { exact: true })).toBeVisible();
  });
}

test("plugin workspace uses compact controls without implementation credits in its help", async ({ page }) => {
  await page.goto("/"); await page.getByRole("button", { name: "Plugins", exact: true }).click();
  await expect(page.getByRole("switch", { name: "Live C# checking", exact: true })).toBeChecked();
  await page.getByRole("button", { name: "Documentation", exact: true }).click();
  await expect(page.locator(".documentation")).toBeVisible();
  await expect(page.locator(".documentation")).not.toContainText(/Vue\s*Bits/i);
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`Ruffle diagnostic options save independently at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await page.getByRole("button", { name: "Open settings", exact: true }).click();
    await page.getByRole("button", { name: "Performance", exact: true }).click();
    const renderer = page.getByLabel(/^Ruffle renderer/), quality = page.getByLabel(/^Ruffle quality/);
    await expect(renderer).toHaveValue("0"); await expect(quality).toHaveValue("0");
    await expect(renderer).toBeDisabled(); await expect(quality).toBeDisabled();
    const engine = page.getByLabel(/^AQW engine/);
    await engine.selectOption("1");
    await renderer.selectOption("1"); await quality.selectOption("4");
    await engine.selectOption("0");
    await expect(renderer).toBeDisabled(); await expect(renderer).toHaveValue("1");
    await engine.selectOption("1");
    await expect(quality).toHaveValue("4");
    await expect(page.getByLabel(/^Flash render quality/)).toHaveValue("0");
    expect(await page.locator(".modern-settings").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await renderer.scrollIntoViewIfNeeded();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/ruffle-diagnostics-${colorScheme}.png` });
    await page.getByRole("button", { name: "Save settings", exact: true }).click();
    const saved = await page.evaluate(() => (window as any).savedPreferences);
    expect(saved.RuffleRenderer).toBe(1); expect(saved.RuffleQuality).toBe(4);
    expect(saved.RenderQuality).toBe(0); expect(saved.RenderingProfile).toBe(0);
    await page.evaluate(() => (window as any).completeSettingsSave());
    await expect(page.getByText("Settings are up to date.", { exact: true })).toBeVisible();
  });
}

test.describe("operation motion", () => {
  test.use({ reducedMotion: "no-preference" });
  test("status animation pauses when its workspace is hidden", async ({ page }) => {
    await page.goto("/"); await page.getByRole("button", { name: "Open settings", exact: true }).click();
    await page.getByRole("button", { name: "Save settings", exact: true }).click();
    const marker = page.locator(".modern-settings .status-mark"), ring = marker.locator(".status-mark-ring");
    await expect(marker).toHaveAttribute("data-status", "running");
    const initial = await ring.getAttribute("stroke-dashoffset");
    await expect.poll(() => ring.getAttribute("stroke-dashoffset")).not.toBe(initial);
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true }).click();
    await expect(marker).toBeHidden();
    await expect.poll(() => ring.getAttribute("stroke-dashoffset")).toBe("0");
    await page.getByRole("button", { name: "Open settings", exact: true }).click();
    await expect.poll(() => ring.getAttribute("stroke-dashoffset")).not.toBe("0");
    await page.evaluate(() => (window as any).completeSettingsSave());
    await expect(marker).toHaveAttribute("data-status", "done");
  });
});
