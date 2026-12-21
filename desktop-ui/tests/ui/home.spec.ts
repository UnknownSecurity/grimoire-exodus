import { test, expect } from "@playwright/test";
import path from "node:path";

test.beforeEach(async ({ page }) => {
  // Synthetic host data only; these tests never attach to a native client.
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const snapshot = { version: "1.9.0-prerelease.1", homeVisible: true, hideDeviceStats: true,
      windowState: "Normal", activeSessionId: null, multiClientEnabled: false, canCreateClient: false, sessions: [],
      activeBot: { running: false, name: "Untitled Bot", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: false, cell: "", pad: "", cells: [], pads: [] }, options: {} };
    const release = { id: "preview", tag: "v1.9.0", name: "Grimoire Exodus v1.9.0", prerelease: true,
      publishedAt: "2026-12-21T00:00:00Z", url: "https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/v1.9.0",
      body: "# Release highlights\n\n## Plugins\n\n- **Plugin Studio** with `SDK 1.0`\n- Rendered release descriptions\n\n> Pre-release build\n\n| Feature | Status |\n| --- | --- |\n| Studio | Ready |\n\n```csharp\nawait Context.DelayAsync(1000, token);\n```\n\n[Full changelog](https://github.com/UnknownSecurity/grimoire-exodus/compare/v1.8.0...v1.9.0)" };
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string }) => {
        let result: unknown = { accepted: true };
        if (message.method === "app.getBootstrap") result = snapshot;
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [], quickBotsLoading: false };
        if (message.method === "home.content.releases") result = { operationId: "releases" };
        if (message.method === "workspace.operation") result = { complete: true, result: { releases: [release], source: "https://github.com/UnknownSecurity/grimoire-exodus/releases", fetchedAt: "2026-12-21T00:00:00Z", hasMore: false } };
        queueMicrotask(() => listeners.forEach(listener => listener({ data: { protocol: message.protocol, id: message.id, ok: true, result } })));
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
    await expect(page.getByText("v1.9.0-prerelease.1", { exact: true })).toBeVisible();
    for (const label of ["Show 1.9.0 · Pre-release", "Show Plugin SDK 1.0", "Show Official Artix calendar"]) {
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
    await expect(page.getByText("v1.9.0-prerelease.1", { exact: true })).toBeVisible();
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
}
