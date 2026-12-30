import { test, expect, type Page } from "@playwright/test";

async function installHost(page: Page, count = 6, canCreate = false) {
  await page.addInitScript(({ count, canCreate }) => {
    const host = window as any;
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const sessions = Array.from({ length: count }, (_, i) => ({
      id: `00000000-0000-4000-8000-${String(i + 1).padStart(12, "0")}`,
      title: `Synthetic client ${i + 1}`, state: "Ready", engine: "FlashActiveX", isActive: i === 0,
      isLoggedIn: true, supportControlled: i === 1, ping: 42, botRunning: false, loadProgress: 100
    }));
    const state = { version: "1.10.0", homeVisible: false, hideDeviceStats: false, nativeTooltips: true,
      windowState: "Normal", activeSessionId: sessions[0].id, multiClientEnabled: true, canCreateClient: canCreate,
      sessions, systemMetrics: { cpuPercent: 12.3, memoryBytes: 268435456 },
      activeBot: { running: false, name: "", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" },
      update: { available: false, version: "", isPrerelease: false, installing: false },
      location: { available: true, cell: "Synthetic cell", pad: "Synthetic pad", cells: ["Synthetic cell"], pads: ["Synthetic pad"] }, options: {} };
    host.footerRequests = [];
    let sequence = 0;
    host.publishFooterState = () => listeners.forEach(listener => listener({ data: { protocol: "1.0", event: "app.stateChanged",
      sequence: ++sequence, payload: structuredClone(state) } }));
    host.republishFooterBoundsRemaining = 0;
    Object.defineProperty(window, "chrome", { configurable: true, value: { webview: {
      addEventListener: (_: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: any) => {
        host.footerRequests.push(message);
        let result: unknown = { accepted: true };
        if (message.method === "app.getBootstrap") result = state;
        if (message.method === "home.state") result = { accounts: [], quickBots: [] };
        queueMicrotask(() => {
          listeners.forEach(listener => listener({ data: { protocol: "1.0", id: message.id, ok: true, result } }));
          if (message.method === "ui.footerOverlay" && message.params.visible && host.republishFooterBoundsRemaining > 0) {
            host.republishFooterBoundsRemaining--;
            host.publishFooterState();
          }
        });
      }
    } } });
  }, { count, canCreate });
}

for (const colorScheme of ["dark", "light"] as const) {
  test(`compact footer preserves game space and client limits (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await installHost(page);
    await page.goto("/");
    const footer = page.locator("footer.statusbar");
    await expect(footer.locator(".client-tab")).toHaveCount(6);
    await expect(page.locator("main .client-tabs")).toHaveCount(0);
    await expect(footer.getByRole("button", { name: "New client", exact: true })).toHaveCount(0);
    await expect(footer.getByRole("button", { name: "Open plugins", exact: true })).toHaveCount(0);
    await expect(footer.locator(".footer-metrics")).toContainText("42 ms");
    await expect(footer.locator(".footer-metrics")).toContainText("256 MB");
    await expect(footer.locator(".footer-metrics")).toContainText("12.3%");
    await expect(footer.getByRole("button", { name: "Open bank", exact: true })).toBeVisible();
    const bounds = await footer.boundingBox();
    expect(bounds!.height).toBeLessThanOrEqual(30);
    expect(await footer.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    expect((await page.locator(".game-slot").boundingBox())!.y).toBeLessThan(60);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/footer-${colorScheme}.png` });
  });
}

test("Vue hover menus stay open over items and dismiss after leaving, including support-locked clients", async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await installHost(page, 3, true);
  await page.goto("/");
  const footer = page.locator("footer");
  await footer.locator(".footer-metrics").hover();
  const metrics = page.getByRole("menu", { name: "Performance actions" });
  await expect(metrics).toBeVisible();
  await metrics.getByRole("menuitem", { name: "Reclaim unused process memory" }).hover();
  await page.waitForTimeout(300);
  await expect(metrics).toBeVisible();
  await page.mouse.move(450, 200);
  await expect(metrics).toHaveCount(0);
  await footer.locator(".client-tab-wrap").nth(1).click({ button: "right" });
  const client = page.getByRole("menu", { name: "Client actions" });
  await expect(client.getByRole("menuitem", { name: "Open client", exact: true })).toBeDisabled();
  await client.getByRole("menuitem", { name: "Pause Legionnaire support" }).hover();
  await page.waitForTimeout(300);
  await expect(client).toBeVisible();
  await page.screenshot({ path: "../.tools/ui-validation-artifacts/footer-vue-menu.png" });
  await page.mouse.move(450, 200);
  await expect(client).toHaveCount(0);
  const overlay = await page.evaluate(() => (window as any).footerRequests.filter((request: any) => request.method === "ui.footerOverlay"));
  expect(overlay.some((request: any) => request.params.visible === true)).toBe(true);
  expect(overlay.at(-1).params.visible).toBe(false);
  expect(await page.evaluate(() => (window as any).footerRequests.some((request: any) => request.method === "ui.footerMenu"))).toBe(false);
});

test("plus follows the last client, scrolls with an unlimited list, and exposes keyboard controls", async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await installHost(page, 32, true);
  await page.goto("/");
  const footer = page.locator("footer");
  const plus = footer.getByRole("button", { name: "New client", exact: true });
  await expect(plus).not.toBeInViewport();
  await footer.locator(".client-tabs").hover();
  await page.mouse.wheel(0, 250);
  await expect.poll(() => footer.locator(".client-tabs").evaluate(element => element.scrollLeft)).toBeGreaterThan(0);
  await footer.locator(".client-tabs").evaluate(element => { element.scrollLeft = element.scrollWidth; });
  await expect(plus).toBeInViewport();
  const last = await footer.locator(".client-tab").last().boundingBox();
  const add = await plus.boundingBox();
  expect(add!.x - last!.x - last!.width).toBeGreaterThanOrEqual(0);
  expect(add!.x - last!.x - last!.width).toBeLessThanOrEqual(8);
  expect(await footer.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
  await plus.focus(); await page.keyboard.press("ArrowUp");
  const menu = page.getByRole("menu", { name: "New client actions" });
  await expect(menu.getByRole("menuitem", { name: "Open new client", exact: true })).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(menu).toHaveCount(0);
  await expect(plus).toBeFocused();
  await plus.click();
  expect(await page.evaluate(() => (window as any).footerRequests.some((request: any) => request.method === "sessions.create"))).toBe(true);
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Plugins", exact: true }).click();
  await expect(page.locator(".sidebar-beta")).toHaveText("BETA");
  await expect(page.locator(".sidebar-beta")).toBeInViewport();
});

test("renaming uses a Vue form and retains the selected client ID", async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await installHost(page, 2, true);
  await page.goto("/");
  await page.locator(".client-tab-wrap").first().click({ button: "right" });
  await page.getByRole("menuitem", { name: "Edit client name", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "Edit client name", exact: true });
  await expect(dialog.getByRole("textbox", { name: "Client name", exact: true })).toHaveValue("Synthetic client 1");
  await dialog.getByRole("textbox", { name: "Client name", exact: true }).fill("Synthetic alias");
  await dialog.getByRole("button", { name: "Save", exact: true }).click();
  await expect(dialog).toHaveCount(0);
  const requests = await page.evaluate(() => (window as any).footerRequests.filter((request: any) => request.method === "footer.action"));
  expect(requests.at(-1).params).toEqual({ action: "rename", name: "Synthetic alias", sessionId: "00000000-0000-4000-8000-000000000001" });
});

test("client hover menu stays stable when the native host republishes client state", async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await installHost(page, 2, true);
  await page.goto("/");
  await page.evaluate(() => { (window as any).republishFooterBoundsRemaining = 6; });
  await page.locator(".client-tab-wrap").first().hover();
  const menu = page.getByRole("menu", { name: "Client actions", exact: true });
  await expect(menu).toBeVisible();
  await menu.getByRole("menuitem", { name: "Edit client name", exact: true }).hover();
  await page.waitForTimeout(350);
  for (let i = 0; i < 3; i++) {
    await page.evaluate(() => (window as any).publishFooterState());
    await expect(menu).toBeVisible();
  }
  const placements = () => page.evaluate(() => (window as any).footerRequests.filter((request: any) => request.method === "ui.footerOverlay" && request.params.visible).length);
  expect(await placements()).toBe(1);
  await menu.getByRole("menuitem", { name: "Edit client name", exact: true }).click();
  const input = page.getByRole("textbox", { name: "Client name", exact: true });
  await input.fill("Synthetic draft");
  await page.evaluate(() => (window as any).publishFooterState());
  await expect(input).toHaveValue("Synthetic draft");
  expect(await placements()).toBe(2);
});
