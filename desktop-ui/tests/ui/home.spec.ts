import { test, expect } from "@playwright/test";
import path from "node:path";
import { faqEntries } from "../../src/faqContent";

// Software adapter exercises WebGPU shaders in headless CI, with the browser sandbox intact.
test.use({ launchOptions: { args: ['--enable-unsafe-webgpu', '--use-angle=swiftshader'] } });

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
    (window as any).updateActiveLoading = (progress: number, state: string) => {
      const session = snapshot.sessions.find((item: any) => item.id === snapshot.activeSessionId);
      Object.assign(session!, { loadProgress: progress, state, isReady: state === 'Ready' || state === 'Running' });
      listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: frameSequence++, payload: structuredClone(snapshot) } }));
    };
    (window as any).setClientLoading = (progress: number, state = 'Initializing', engine = 'FlashActiveX') => {
      Object.assign(snapshot, { homeVisible: false, activeSessionId: 'loading-fixture',
        sessions: [{ id: 'loading-fixture', title: 'Synthetic client', engine, isActive: true, isLoggedIn: false,
          state, isReady: state === 'Ready' || state === 'Running', loadProgress: progress, botRunning: state === 'Running',
          botName: '', botIndex: 0, commandCount: 0, ping: null }] });
      listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: frameSequence++, payload: structuredClone(snapshot) } }));
    };
    testHost.activateNativeClient = () => {
      const id = 'ab232874-66b5-4d8b-b354-26e9c1a9424a';
      Object.assign(snapshot, { nativeTooltips: true, homeVisible: false, activeSessionId: id,
        sessions: [{ id, title: 'Preview client', engine: 'FlashActiveX', isActive: true, isLoggedIn: false, state: 'Ready', loadProgress: 100, botRunning: false, botName: '', botIndex: 0, commandCount: 0, ping: null }] });
      listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: 1, payload: structuredClone(snapshot) } }));
    };
    let frameSequence = 100;
    (window as any).selectRuffleFixture = (index: number, home = false) => {
      const ids = ['ruffle-fixture-a', 'ruffle-fixture-b'];
      Object.assign(snapshot, { homeVisible: home, activeSessionId: ids[index], multiClientEnabled: true,
        sessions: ids.map((id, position) => ({ id, title: `Ruffle fixture ${position + 1}`, engine: 'Ruffle', isActive: position === index,
          isLoggedIn: false, state: 'Ready', loadProgress: 100, botRunning: position !== index, botName: '', botIndex: 0, commandCount: 0, ping: null })) });
      listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: frameSequence++, payload: structuredClone(snapshot) } }));
    };
    (window as any).mountRuffleFixtures = () => {
      ['ruffle-fixture-a', 'ruffle-fixture-b'].forEach((sessionId, index) => listeners.forEach(listener => listener({ data: {
        protocol: '1.0', event: 'engine.ruffle.mount', sequence: frameSequence++, payload: { sessionId, name: `grimoire-ruffle-fixture-${index}`,
          source: `http://127.0.0.1:54444/synthetic-fixture-${index}/index.html` }
      } })));
      (window as any).selectRuffleFixture(0);
    };
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { protocol: string; id: string; method: string; params: Record<string, unknown> }) => {
        testHost.nativeRequests.push({ method: message.method, params: message.params });
        const reply = (result: unknown, error?: string) => listeners.forEach(listener => listener({ data:
          { protocol: message.protocol, id: message.id, ok: !error, result, error: error ? { code: "TEST", message: error } : undefined } }));
        let result: unknown = { accepted: true };
        if (message.method === 'ui.notifications.sync') result = { shown: Boolean((window as any).acceptNativeNotifications) };
        if (message.method === 'ui.tooltip.show') {
          if (testHost.rejectNativeTooltip) { queueMicrotask(() => reply(undefined, 'Preview native tooltip failure')); return; }
          result = { shown: true };
        }
        if (message.method === "app.getBootstrap") result = snapshot;
        if (message.method === "home.getState") result = { success: true, accounts: [], quickBots: [], quickBotsLoading: false, message: location.search.includes("home-notice") ? "Synthetic Home feedback." : "" };
        if (message.method === "home.content.releases") result = { operationId: "releases" };
        if (message.method === "home.content.calendar") result = { operationId: "calendar" };
        if (message.method === "plugins.project") result = { name: "MyPlugin", source: "public class Preview { }" };
        if (message.method === "plugins.status") result = { state: "Idle", output: [] };
        if (message.method === "settings.releases") result = { operationId: "versions" };
        if (message.method === "settings.install") result = { operationId: "install" };
        if (message.method === "plugins.check") result = { operationId: "check" };
        if (message.method === "settings.load") result = { preferences, bindings: [], currentVersion: "1.9.0", nativeRuffleAvailable: true, gameEngineAtStartup: 0 };
        if (message.method === "settings.save") {
          testHost.savedPreferences = message.params.preferences;
          testHost.completeSettingsSave = (outcome = "done") => {
            if (outcome === "failed") reply(undefined, "Preview save failed.");
            else if (outcome === "cancelled") reply({ cancelled: true });
            else reply({ saved: true, message: "Settings saved." });
          };
          return;
        }
        if (message.method === "workspace.operation" && new URLSearchParams(location.search).has("release-error") && message.params.operationId === "releases") { queueMicrotask(() => reply(undefined, "The public release feed is unavailable.")); return; }
        if (message.method === 'workspace.operation' && message.params.operationId === 'calendar' && location.search.includes('calendar-error') && !(window as any).calendarRecovered) {
          queueMicrotask(() => reply(undefined, 'Calendar unavailable')); return;
        }
        const calendarDay = new Date(), tomorrow = new Date(calendarDay);
        tomorrow.setDate(tomorrow.getDate() + 1);
        const dateKey = (date: Date) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
        if (message.method === "workspace.operation") result = { complete: true, result: message.params.operationId === "calendar"
          ? { events: location.search.includes('calendar-empty') ? [] : location.search.includes('calendar-next') ? [
            { title: 'Expired fixture', date: dateKey(new Date(calendarDay.getFullYear(), calendarDay.getMonth(), calendarDay.getDate() - 1)), endExclusive: dateKey(calendarDay), kind: 'boost', url: 'https://www.artix.com/calendar/' },
            { title: 'Next fixture event', date: dateKey(tomorrow), endExclusive: null, kind: 'boost', url: 'https://www.artix.com/calendar/' }
          ] : [
            { title: 'Synthetic boost event', date: dateKey(calendarDay), endExclusive: dateKey(tomorrow), kind: 'boost', url: 'https://www.artix.com/calendar/' }
          ], source: 'https://www.artix.com/calendar/', fetchedAt: new Date().toISOString() }
          : message.params.operationId === "check"
          ? { diagnostics: [] } : message.params.operationId === "versions" ? { releases: [
            { tag: "v1.9.0", version: "1.9.0", current: !location.search.includes('refreshed'), refresh: location.search.includes('refreshed'), prerelease: location.search.includes('refreshed') && !location.search.includes('stable'), canInstall: true },
            { tag: "v1.8.0", version: "1.8.0", current: false, prerelease: false, canInstall: true },
            { tag: "v2.0.0", version: "2.0.0", current: false, prerelease: true, canInstall: true }
          ] } : message.params.operationId === "install" ? { installed: false } : { releases: [release], source: "https://github.com/UnknownSecurity/grimoire-exodus/releases", fetchedAt: "2026-12-21T00:00:00Z", hasMore: false } };
        if (message.method === "bots.start" || message.method === "bots.stop") {
          if ((window as any).failNextAction) { (window as any).failNextAction = false; queueMicrotask(() => reply(undefined, "Synthetic action failure.")); return; }
          snapshot.activeBot.running = message.method === "bots.start";
          queueMicrotask(() => listeners.forEach(listener => listener({ data: { protocol: "1.0", event: "app.stateChanged", sequence: frameSequence++, payload: structuredClone(snapshot) } })));
        }
        queueMicrotask(() => reply(result));
      }
    };
    const browserWindow = window as unknown as { chrome?: { webview?: typeof channel } };
    browserWindow.chrome = browserWindow.chrome ?? {};
    browserWindow.chrome.webview = channel;
    (window as any).closeNativeNotification = (id: string) => listeners.forEach(listener => listener({ data: {
      protocol: '1.0', event: 'ui.notification.closed', sequence: frameSequence++, payload: { id }
    } }));
  });
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.fulfill({ path: path.resolve("../app/Resources/Home/images", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`Modern loading follows native progress and readiness at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
    await page.addInitScript(() => Object.defineProperty(navigator, 'gpu', { value: undefined, configurable: true }));
    await page.goto('/');
    await expect(page.getByRole('region', { name: 'Release Notes', exact: true })).toBeVisible();
    await page.evaluate(() => (window as any).setClientLoading(0));
    const loader = page.getByRole('region', { name: 'Client loading', exact: true });
    await expect(loader).toBeVisible();
    await expect(loader.getByRole('status')).toHaveText('Preparing your client…');
    await page.evaluate(() => (window as any).setClientLoading(37));
    await expect(loader.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '37');
    await expect(loader.locator('.client-loading-percent')).toHaveText('37%');
    await expect(loader.locator('.client-shard-fallback i')).toHaveCount(16);
    await expect(loader.locator('.client-shard-fallback i').first()).toHaveCSS('animation-name', 'none');
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/client-loading-${colorScheme}.png` });
    await page.evaluate(() => (window as any).setClientLoading(100));
    await expect(loader.getByRole('status')).toHaveText('Connecting the game bridge…');
    await expect(loader).toBeVisible();
    await page.evaluate(() => (window as any).setClientLoading(100, 'Ready'));
    await expect(loader).toHaveCount(0);
    await page.evaluate(() => (window as any).setClientLoading(100, 'Running'));
    await expect(loader).toHaveCount(0);
    await page.evaluate(() => (window as any).setClientLoading(48, 'Faulted'));
    await expect(loader.getByRole('status')).toHaveText('Client initialization failed');
    await expect(loader).toHaveAttribute('aria-busy', 'false');
  });
}

test('Calendar quick info is a compact event card above Bot Manager', async ({ page }) => {
  await page.goto('/');
  const card = page.getByRole('region', { name: 'Calendar quick info' });
  await expect(card).toContainText('Happening now');
  await expect(card).toContainText('Synthetic boost event');
  await expect(card.locator('details')).toHaveCount(0);
  const cardBounds = await card.boundingBox();
  const managerBounds = await page.locator('.home-accordion').filter({ hasText: 'Bot Manager' }).boundingBox();
  expect(cardBounds!.y).toBeLessThan(managerBounds!.y);
  expect(cardBounds!.height).toBeLessThanOrEqual(60);
  await card.getByRole('button', { name: 'Open Calendar' }).click();
  await expect(page.getByRole('region', { name: 'Official calendar' })).toBeVisible();
});

test('Calendar quick info handles empty and failed feeds with retry', async ({ page }) => {
  await page.goto('/?calendar-empty');
  await expect(page.getByRole('region', { name: 'Calendar quick info' })).toContainText('No current events');
  await page.goto('/?calendar-error');
  const card = page.getByRole('region', { name: 'Calendar quick info' });
  await expect(card).toContainText('Calendar unavailable');
  await page.evaluate(() => (window as any).calendarRecovered = true);
  await card.getByRole('button', { name: 'Retry calendar summary' }).click();
  await expect(card).toContainText('Synthetic boost event');
});

test('Calendar summary excludes an event on its end date and picks the next event', async ({ page }) => {
  await page.goto('/?calendar-next');
  const card = page.getByRole('region', { name: 'Calendar quick info' });
  await expect(card).toContainText('Next on the calendar');
  await expect(card).toContainText('Next fixture event');
  await expect(card).not.toContainText('Expired fixture');
});

test('Vue loading covers Ruffle while keeping its frame mounted', async ({ page }) => {
  await page.route('http://127.0.0.1:54444/**', route => route.fulfill({ contentType: 'text/html', body: '<!doctype html><body>Fixture game</body>' }));
  await page.goto('/');
  await expect(page.getByRole('region', { name: 'Release Notes', exact: true })).toBeVisible();
  await page.evaluate(() => (window as any).mountRuffleFixtures());
  const frames = page.locator('.ruffle-frame-stack iframe');
  await expect(frames).toHaveCount(2);
  const original = await frames.first().getAttribute('src');
  await page.evaluate(() => (window as any).updateActiveLoading(33, 'Initializing'));
  const loader = page.getByRole('region', { name: 'Client loading', exact: true });
  await expect(loader.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '33');
  const bounds = (await loader.boundingBox())!;
  expect(await page.evaluate(({ x, y }) => Boolean(document.elementFromPoint(x, y)?.closest('.client-loading')),
    { x: bounds.x + bounds.width / 2, y: bounds.y + bounds.height / 2 })).toBe(true);
  await expect(frames.first()).toHaveAttribute('src', original!);
  await expect(frames.first()).toHaveCSS('display', 'block');
  await page.evaluate(() => (window as any).updateActiveLoading(100, 'Ready'));
  await expect(loader).toHaveCount(0);
  await expect(frames).toHaveCount(2);
  await expect(frames.first()).toHaveAttribute('src', original!);
});

test('FAQ tutorials, search and contact actions work without leaving Home', async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await page.goto('/');
  const faqButton = page.getByRole('button', { name: 'FAQ', exact: true });
  const calendarBounds = await page.getByRole('button', { name: 'Calendar', exact: true }).boundingBox();
  expect((await faqButton.boundingBox())!.y).toBeGreaterThan(calendarBounds!.y);
  await faqButton.click();
  const faq = page.getByRole('region', { name: 'Frequently asked questions' });
  await expect(faq).toBeVisible();
  const search = faq.getByRole('combobox', { name: 'Search frequently asked questions' });
  await expect(faq.getByRole('article')).toHaveCount(0);
  await search.fill('load and start');
  await faq.getByRole('option', { name: 'How do I load and start a GBot? Tutorials', exact: true }).click();
  await expect(faq.locator('.faq-answer li')).toHaveCount(4);
  await expect(faq.getByRole('listbox')).toHaveCount(0);
  await search.fill('RAM');
  await faq.getByRole('option', { name: /What does Reclaim unused memory do/ }).click();
  await expect(faq.getByRole('article')).toContainText('Chromium manages its own JavaScript heap');
  await search.fill('no such synthetic question');
  await expect(faq.getByRole('article')).toHaveCount(0);
  await expect(faq.getByRole('status')).toHaveText('No matching questions. Try another phrase, or contact us below.');
  await faq.getByRole('button', { name: 'Clear FAQ search' }).click();
  await faq.getByRole('button', { name: 'Contact on Reddit' }).click();
  await faq.getByRole('button', { name: 'GitHub issue' }).click();
  expect(await page.evaluate(() => (window as any).nativeRequests.filter((request: any) => request.method === 'home.link.open').map((request: any) => request.params.address))).toEqual([
    'https://www.reddit.com/user/Helpful_Cow466/', 'https://github.com/UnknownSecurity/grimoire-exodus/issues/new'
  ]);
  await page.screenshot({ path: '../.tools/ui-validation-artifacts/home-faq.png' });
  await faq.getByRole('button', { name: 'Report issue form' }).click();
  await expect(page.locator('.report-form')).toBeVisible();
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`FAQ starts with centered search and hidden items at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto('/');
    await page.getByRole('button', { name: 'FAQ', exact: true }).click();
    const faq = page.getByRole('region', { name: 'Frequently asked questions' });
    const search = faq.getByRole('combobox');
    await expect(search).toHaveAttribute('aria-expanded', 'false');
    await expect(faq.getByRole('article')).toHaveCount(0);
    await expect(faq.getByRole('option')).toHaveCount(0);
    await expect(faq.locator('details')).toHaveCount(0);
    const searchBounds = (await faq.locator('.faq-search-home').boundingBox())!;
    const area = (await faq.locator('.faq-main').boundingBox())!;
    expect(Math.abs(searchBounds.x + searchBounds.width / 2 - area.x - area.width / 2)).toBeLessThan(2);
    expect(Math.abs(searchBounds.y + searchBounds.height / 2 - area.y - area.height / 2)).toBeLessThan(2);
    await expect(faq.getByRole('button', { name: 'Report issue form' })).toBeInViewport();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/faq-search-empty-${colorScheme}.png` });
    await search.fill('bot');
    await expect(faq.getByRole('option')).toHaveCount(8);
    await expect(search).toHaveAttribute('aria-expanded', 'true');
    await expect(faq.getByRole('article')).toHaveCount(0);
    const popupBounds = (await faq.locator('.faq-autocomplete').boundingBox())!;
    expect(popupBounds.y + popupBounds.height).toBeLessThanOrEqual(588);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/faq-search-suggestions-${colorScheme}.png` });
    await search.press('ArrowDown');
    const firstId = await faq.getByRole('option').first().getAttribute('id');
    await expect(search).toHaveAttribute('aria-activedescendant', firstId!);
    await search.press('ArrowUp');
    const last = faq.getByRole('option').last();
    await expect(search).toHaveAttribute('aria-activedescendant', (await last.getAttribute('id'))!);
    const question = await last.locator('strong').textContent();
    await search.press('Enter');
    await expect(faq.getByRole('heading', { name: question!, exact: true })).toBeFocused();
    await expect(faq.getByRole('listbox')).toHaveCount(0);
    await expect(faq.getByRole('article')).toHaveCount(1);
    await faq.getByRole('button', { name: 'Close FAQ answer' }).click();
    await expect(search).toHaveValue('');
    await expect(search).toBeFocused();
    await expect(faq.getByRole('article')).toHaveCount(0);
  });
}

for (const colorScheme of ['dark', 'light'] as const) {
  test(`FAQ view all keeps searchable, expandable questions at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    await page.goto('/');
    await page.getByRole('button', { name: 'FAQ', exact: true }).click();
    const faq = page.getByRole('region', { name: 'Frequently asked questions' });
    const viewAll = faq.getByRole('button', { name: 'View all questions', exact: true });
    await expect(viewAll).toBeInViewport();
    await viewAll.click();
    const catalogue = faq.getByRole('region', { name: 'All FAQ questions', exact: true });
    const search = faq.getByRole('searchbox', { name: 'Search frequently asked questions' });
    await expect(catalogue.locator('details')).toHaveCount(faqEntries.length);
    await expect(catalogue.locator('details[open]')).toHaveCount(0);
    await expect(catalogue.getByRole('status')).toHaveText(`${faqEntries.length} questions`);
    const firstCard = (await catalogue.locator('details').nth(0).boundingBox())!;
    const secondCard = (await catalogue.locator('details').nth(1).boundingBox())!;
    expect(Math.abs(firstCard.y - secondCard.y)).toBeLessThan(2);
    expect(secondCard.x).toBeGreaterThanOrEqual(firstCard.x + firstCard.width);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/faq-grid-${colorScheme}.png` });
    await catalogue.locator('summary').last().scrollIntoViewIfNeeded();
    await expect(search).not.toBeInViewport();
    await expect(faq.getByRole('button', { name: 'Back to search' })).not.toBeInViewport();
    await search.fill('load and start');
    await expect.poll(() => catalogue.locator('details').count()).toBeLessThan(faqEntries.length);
    await expect(faq.getByRole('listbox')).toHaveCount(0);
    const question = catalogue.locator('summary').filter({ hasText: 'How do I load and start a GBot?' });
    await question.focus();
    await question.press('Enter');
    await expect(catalogue.locator('details[open] li')).toHaveCount(4);
    await expect(catalogue.locator('details[open] li').first()).toBeInViewport();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/faq-view-all-${colorScheme}.png` });
    await search.fill('unmatched synthetic phrase');
    await expect(catalogue.locator('details')).toHaveCount(0);
    await expect(catalogue.getByRole('status')).toHaveText(`0 of ${faqEntries.length} questions`);
    await expect(catalogue).toContainText('No matching questions');
    await faq.getByRole('button', { name: 'Clear FAQ search' }).click();
    await expect(catalogue.locator('details')).toHaveCount(faqEntries.length);
    await faq.getByRole('button', { name: 'Back to search' }).click();
    await expect(faq.getByRole('combobox')).toHaveValue('');
    await expect(faq.getByRole('combobox')).toBeFocused();
    await expect(catalogue).toHaveCount(0);
    await expect(faq.locator('details')).toHaveCount(0);
    await expect(faq.getByRole('button', { name: 'View all questions' })).toBeVisible();
    await faq.getByRole('combobox').fill('RAM');
    await expect(faq.getByRole('option', { name: /What does Reclaim unused memory do/ })).toBeVisible();
  });
}

test('FAQ suggestions dismiss with Escape or blur and contain global update guidance', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'FAQ', exact: true }).click();
  const faq = page.getByRole('region', { name: 'Frequently asked questions' });
  const search = faq.getByRole('combobox');
  await search.fill('prerelease');
  await expect(faq.getByRole('option', { name: /How do I check for updates and choose stable or experimental releases/ })).toBeVisible();
  await expect(faq.getByRole('option', { name: /1\.10\.0/ })).toHaveCount(0);
  await search.press('Escape');
  await expect(search).toHaveAttribute('aria-expanded', 'false');
  await expect(faq.getByRole('article')).toHaveCount(0);
  await search.press('ArrowDown');
  await expect(search).toHaveAttribute('aria-expanded', 'true');
  await search.press('Tab');
  await faq.getByRole('button', { name: 'Contact on Reddit' }).focus();
  await expect(search).toHaveAttribute('aria-expanded', 'false');
  await search.fill('prerelease');
  await faq.getByRole('option', { name: /How do I check for updates and choose stable or experimental releases/ }).click();
  await expect(faq.getByRole('article')).toContainText('Settings → Advanced');
  await expect(faq.getByRole('article')).not.toContainText('1.10.0');
});

test('Community repository is marked done in the Home roadmap', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Development Roadmap' }).click();
  await expect(page.locator('.roadmap-list li').filter({ hasText: 'Community-maintained bot repository' })).toContainText('Done');
});

test.describe('WebGPU loader', () => {
  test('provided AeroShards renders and releases its canvas after readiness', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await page.goto('/');
    const supported = await page.evaluate(async () => Boolean(await (navigator as any).gpu?.requestAdapter()));
    test.skip(!supported, 'A WebGPU adapter is unavailable in this graphical environment.');
    const errors: string[] = [];
    page.on('pageerror', error => errors.push(error.message));
    await expect(page.getByRole('region', { name: 'Release Notes', exact: true })).toBeVisible();
    await page.evaluate(() => (window as any).setClientLoading(61));
    const canvas = page.locator('.aero-shards-canvas');
    await expect.poll(async () => canvas.evaluateAll(elements => elements.some(element => (element as HTMLCanvasElement).width > 300))).toBe(true);
    await page.evaluate(() => new Promise<void>(resolve => {
      let frames = 0;
      const tick = () => ++frames >= 12 ? resolve() : requestAnimationFrame(tick);
      requestAnimationFrame(tick);
    }));
    await expect(canvas).toBeVisible();
    await expect(page.locator('.client-shard-fallback')).toHaveCount(0);
    await page.screenshot({ path: '../.tools/ui-validation-artifacts/client-loading-webgpu.png' });
    expect(errors).toEqual([]);
    await page.evaluate(() => (window as any).setClientLoading(100, 'Ready'));
    await expect(canvas).toHaveCount(0);
  });
});

test("News shows current release notes from the Releases feed", async ({ page }) => {
  await page.goto("/");
  const notes = page.getByRole("region", { name: "Release Notes", exact: true });
  await expect(notes.getByRole("heading", { name: "Grimoire Exodus v1.9.0", exact: true })).toBeVisible();
  await expect(notes.locator(".release-description strong")).toHaveText("Plugin Studio");
  await notes.getByRole("button", { name: "View release", exact: true }).click();
  expect(await page.evaluate(() => (window as any).nativeRequests.some((request: any) => request.method === "home.content.open" && request.params.url.endsWith("/tag/v1.9.0")))).toBe(true);
});
test("News release failures provide a retry action", async ({ page }) => {
  await page.goto("/?release-error");
  const notes = page.getByRole("region", { name: "Release Notes", exact: true });
  await expect(notes.getByRole("alert")).toContainText("unavailable");
  await expect(notes.getByRole("button", { name: "Refresh", exact: true })).toBeEnabled();
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`shared Ruffle frames remain mounted and hidden frames cannot receive input (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 });
    await page.emulateMedia({ colorScheme });
    let navigations = 0;
    await page.route('http://127.0.0.1:54444/**', route => {
      navigations++;
      return route.fulfill({ contentType: 'text/html', body: '<!doctype html><body style="background:#24202d;color:white"><button>Fixture game input</button></body>' });
    });
    await page.goto('/');
    await expect(page.getByText('v1.9.0', { exact: true })).toBeVisible();
    await page.evaluate(() => (window as any).mountRuffleFixtures());
    const frames = page.locator('.ruffle-frame-stack iframe');
    await expect(frames).toHaveCount(2);
    await expect(frames.nth(0)).toHaveCSS('opacity', '1');
    await expect(frames.nth(1)).toHaveCSS('display', 'block');
    await expect(frames.nth(1)).toHaveCSS('opacity', '0');
    await expect(frames.nth(1)).toHaveAttribute('inert', '');
    await expect(frames.nth(1)).toHaveAttribute('tabindex', '-1');
    await expect(frames.nth(1)).toHaveAttribute('aria-hidden', 'true');
    await expect(page.locator('.ruffle-frame-stack')).toHaveCSS('pointer-events', 'auto');
    await expect.poll(() => navigations).toBe(2);
    await page.evaluate(() => (window as any).selectRuffleFixture(1));
    await expect(frames.nth(1)).toHaveCSS('opacity', '1');
    await expect(frames.nth(1)).not.toHaveAttribute('inert');
    await expect(frames.nth(0)).toHaveAttribute('inert', '');
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/ruffle-background-${colorScheme}.png` });
    await page.evaluate(() => (window as any).selectRuffleFixture(1, true));
    await expect(page.locator('.ruffle-frame-stack')).toHaveAttribute('inert', '');
    await expect(page.locator('.ruffle-frame-stack')).toHaveCSS('opacity', '0');
    await expect(page.locator('.ruffle-frame-stack')).toHaveCSS('pointer-events', 'none');
    await expect(frames.nth(1)).toHaveAttribute('inert', '');
    expect(await frames.nth(1).evaluate(element => element.clientWidth)).toBeGreaterThan(0);
    expect(navigations).toBe(2);
  });
}

for (const width of [960, 1130]) {
  for (const colorScheme of ["dark", "light"] as const) {
    test(`Release Notes has no hero at ${width}×620 (${colorScheme})`, async ({ page }) => {
      await page.setViewportSize({ width, height: 620 });
      await page.emulateMedia({ colorScheme });
      await page.goto("/");
      await expect(page.getByRole("region", { name: "Release Notes", exact: true })).toBeVisible();
      await expect(page.getByRole("button", { name: "Account Manager", exact: true })).toBeVisible();
      await expect(page.locator('.home-hero, .news-carousel, [aria-roledescription="carousel"]')).toHaveCount(0);
      const promo = page.locator('.android-promo');
      expect(await promo.evaluate(element => element.previousElementSibling === null)).toBe(true);
      expect(await page.locator('.home-workspace').evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
      await page.screenshot({ path: `../.tools/ui-validation-artifacts/home-no-hero-${width}-${colorScheme}.png` });
    });
  }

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
    await expect(tooltip).toHaveText("Options");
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
    const tooltip = page.getByRole('tooltip'); await expect(tooltip).toHaveText('Options');
    await expect(tooltip).toHaveAttribute('data-native', ''); await expect(tooltip).toHaveCSS('opacity', '0');
    await expect.poll(() => page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.show').length)).toBeGreaterThan(0);
    const request = await page.evaluate(() => (window as any).nativeRequests.filter((item: any) => item.method === 'ui.tooltip.show').at(-1).params);
    expect(request.text).toBe('Options'); expect(request.viewportWidth).toBe(width);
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
  const tooltip = page.getByRole('tooltip'); await expect(tooltip).toHaveText('Options');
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
  test(`native Ruffle quality and saved-engine restart at 960×620 (${colorScheme})`, async ({ page }) => {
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
    await expect(renderer).toBeDisabled(); await quality.selectOption("4");
    await engine.selectOption("0");
    await expect(renderer).toBeDisabled(); await expect(renderer).toHaveValue("0");
    await engine.selectOption("1");
    await expect(quality).toHaveValue("4");
    await expect(page.getByLabel(/^Flash render quality/)).toHaveValue("0");
    expect(await page.locator(".modern-settings").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await renderer.scrollIntoViewIfNeeded();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/ruffle-diagnostics-${colorScheme}.png` });
    await page.getByRole("button", { name: "Save settings", exact: true }).click();
    const saved = await page.evaluate(() => (window as any).savedPreferences);
    expect(saved.RuffleRenderer).toBe(0); expect(saved.RuffleQuality).toBe(4);
    expect(saved.RenderQuality).toBe(0); expect(saved.RenderingProfile).toBe(0);
    await page.evaluate(() => (window as any).completeSettingsSave());
    await expect(page.getByText("Settings are up to date.", { exact: true })).toBeVisible();
    const restart = page.getByRole("button", { name: "Restart with saved engine" });
    await expect(restart).toBeEnabled();
    await restart.click();
    expect(await page.evaluate(() => (window as any).nativeRequests.filter((request: any) => request.method === "settings.restart"))).toHaveLength(1);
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

test("Release Notes and accordions use two columns at 960x620", async ({ page }, testInfo) => {
  await page.setViewportSize({width:960,height:620}); await page.goto("/");
  await expect(page.getByRole("navigation", {name:"Home actions"}).getByRole("button", {name:"Release Notes",exact:true})).toBeVisible();
  const notes = page.getByRole("region", {name:"Release Notes",exact:true});
  await expect(notes).toBeVisible();
  const left = await notes.boundingBox(), right = await page.getByRole("region", {name:"Grimoire Home tools"}).boundingBox();
  expect(right!.x).toBeGreaterThanOrEqual(left!.x + left!.width);
  expect(Math.abs(right!.y-left!.y)).toBeLessThanOrEqual(2);
  expect(await page.locator(".home-workspace").evaluate(element=>element.scrollWidth<=element.clientWidth)).toBe(true);
  await page.screenshot({path:testInfo.outputPath("release-notes-columns.png")});
});
test("Settings use consistent control widths and per-row version actions", async ({page})=>{
  await page.goto("/"); await page.getByRole("button",{name:"Open settings",exact:true}).click();
  await page.getByRole("navigation",{name:"Settings actions"}).getByRole("button",{name:"Performance",exact:true}).click();
  const widths = await page.locator(".modern-settings .setting-row select, .modern-settings .setting-row input[type=number]").evaluateAll(elements=>elements.map(element=>Math.round(element.getBoundingClientRect().width)));
  expect(new Set(widths).size).toBe(1);
  const offsets = await page.locator(".modern-settings .setting-row:has(.settings-toggle)").evaluateAll(rows=>rows.map(row=>{
    const toggle=row.querySelector(".settings-toggle")!.getBoundingClientRect(); const bounds=row.getBoundingClientRect();
    return bounds.right-toggle.right-parseFloat(getComputedStyle(row).paddingRight);
  }));
  expect(offsets.length).toBeGreaterThan(0); expect(offsets.every(offset=>Math.abs(offset)<=1)).toBe(true);
  await page.getByRole("navigation",{name:"Settings actions"}).getByRole("button",{name:"Version",exact:true}).click();
  const table = page.getByRole("table",{name:"Available versions"});
  await expect(table.getByRole("row")).toHaveCount(4);
  await expect(table.getByRole("button",{name:"Use version 1.9.0",exact:true})).toBeDisabled();
  await table.getByRole("button",{name:"Use version 1.8.0",exact:true}).click();
  expect(await page.evaluate(()=>(window as any).nativeRequests.some((request:any)=>request.method==="settings.install"&&request.params.tag==="v1.8.0"))).toBe(true);
});
test("Plugin documentation has collapsible section navigation", async ({page})=>{
  await page.goto("/"); await page.getByRole("navigation",{name:"Main navigation"}).getByRole("button",{name:"Plugins",exact:true}).click();
  await page.getByRole("navigation",{name:"Plugins actions"}).getByRole("button",{name:"Documentation",exact:true}).click();
  const navigation = page.getByRole("navigation",{name:"Documentation sections"});
  await navigation.getByRole("button",{name:"SDK reference",exact:true}).click();
  await expect(page.getByRole("heading",{name:"Available APIs",exact:true})).toBeVisible();
  await navigation.getByRole("button",{name:"Samples",exact:true}).click();
  await expect(page.getByRole("heading",{name:"Bot Run Monitor",exact:true})).toBeVisible();
  await expect(page.getByRole("heading",{name:"Wait for a logged-in client",exact:true})).toBeVisible();
  await expect(page.getByRole("heading",{name:"Remember a plugin preference",exact:true})).toBeAttached();
  await expect(page.getByRole("heading",{name:"Observe a bot until stopped",exact:true})).toBeAttached();
  expect(await page.locator(".docs-layout").evaluate(element=>parseFloat(getComputedStyle(element).transitionDuration))).toBeLessThanOrEqual(0.001);
  await page.emulateMedia({reducedMotion:"no-preference"});
  await expect(page.locator(".docs-layout")).toHaveCSS("transition-duration","0.18s");
  await page.getByRole("button",{name:"Collapse documentation navigation",exact:true}).click();
  await expect(navigation).toBeHidden();
  await page.getByRole("button",{name:"Expand documentation navigation",exact:true}).click();
  await expect(navigation).toBeVisible();
});

for (const channel of ["stable", "prerelease"] as const) test(`same-version refreshed ${channel} can be selected for installation`, async ({page}) => {
  await page.setViewportSize({width:960,height:620});
  await page.emulateMedia({colorScheme:channel === "stable" ? "dark" : "light"});
  await page.goto("/?refreshed&channel=" + channel);
  await page.getByRole("button",{name:"Open settings",exact:true}).click();
  await page.getByRole("navigation",{name:"Settings actions"}).getByRole("button",{name:"Version",exact:true}).click();
  const row=page.getByRole("table",{name:"Available versions"}).getByRole("row").filter({hasText:"1.9.0"});
  await expect(row).toContainText("Refreshed build");
  await expect(row).toContainText(channel === "stable" ? "Stable" : "Experimental");
  await expect(row.getByRole("button",{name:"Use version 1.9.0",exact:true})).toBeEnabled();
  await row.getByRole("button",{name:"Use version 1.9.0",exact:true}).click();
  expect(await page.evaluate(()=>(window as any).nativeRequests.some((request:any)=>request.method==="settings.install"&&request.params.tag==="v1.9.0"))).toBe(true);
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`action feedback uses SwipeToast with dismissal and paused countdown (${colorScheme})`, async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 960, height: 620 }); await page.emulateMedia({ colorScheme }); await page.goto("/");
    await page.evaluate(() => (window as any).activateNativeClient());
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
    const controls = page.getByRole("navigation", { name: "Bot controls actions" });
    await controls.getByRole("button", { name: "Start Bot", exact: true }).click();
    const toast = page.locator(".swipe-toast");
    await expect(toast.getByRole("status")).toHaveText("Bot started");
    const gameBounds = await page.locator('.game-slot').boundingBox();
    const viewportDuringToast = await page.evaluate(() => (window as any).nativeRequests.filter((r:any)=>r.method==='ui.setGameViewport').at(-1)?.params);
    expect(Math.round(viewportDuringToast.y)).toBe(Math.round(gameBounds!.y));
    expect(Math.round(viewportDuringToast.height)).toBe(Math.round(gameBounds!.height));
    await toast.hover();
    await expect.poll(() => toast.locator(".st-fuse").evaluate(element => element.getAnimations()[0]?.playState)).toBe("paused");
    const box = await toast.boundingBox(); expect(box!.x + box!.width).toBeLessThanOrEqual(960);
    await page.screenshot({ path: testInfo.outputPath(`swipe-toast-${colorScheme}.png`) });
    await toast.getByRole("status").focus(); await page.keyboard.press("Escape"); await expect(toast).toHaveCount(0);
    await controls.getByRole("button", { name: "Stop Bot", exact: true }).click();
    await expect(toast.getByRole("status")).toHaveText("Bot stopped");
    await toast.getByRole("button", { name: "Close notification", exact: true }).click(); await expect(toast).toHaveCount(0);
    await page.evaluate(() => (window as any).failNextAction = true);
    await controls.getByRole("button", { name: "Start Bot", exact: true }).click();
    await expect(toast.getByRole("alert")).toContainText("Synthetic action failure.");
    await expect(toast).toHaveAttribute("data-fuse", "none");
    await toast.getByRole("button", { name: "Close notification", exact: true }).click(); await expect(toast).toHaveCount(0);
  });
}

test("Home feedback uses the same dismissible SwipeToast", async ({ page }) => {
  await page.goto("/?home-notice");
  const toast = page.locator(".swipe-toast");
  await expect(toast.getByRole("status")).toHaveText("Synthetic Home feedback.");
  await expect(page.locator(".home-notice")).toHaveCount(0);
  await toast.getByRole("button", { name: "Close notification", exact: true }).click();
  await expect(toast).toHaveCount(0);
});

test("swiping an old notification cannot close its replacement and the new fuse expires", async ({ page }) => {
  await page.goto("/"); await page.evaluate(() => (window as any).activateNativeClient());
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
  const controls = page.getByRole("navigation", { name: "Bot controls actions" });
  const boundsBefore = await page.locator(".game-slot").boundingBox();
  await controls.getByRole("button", { name: "Start Bot", exact: true }).click();
  const toast = page.locator(".swipe-toast"), card = toast.locator(".st-card");
  await expect(card).toContainText("Bot started");
  const box = (await card.boundingBox())!;
  await page.mouse.move(box.x + 50, box.y + 15); await page.mouse.down(); await page.mouse.move(box.x + 50, box.y + 80, { steps: 6 }); await page.mouse.up();
  await controls.getByRole("button", { name: "Stop Bot", exact: true }).click();
  await page.mouse.move(10, 10);
  await expect(card).toContainText("Bot stopped");
  await page.waitForTimeout(450); await expect(card).toContainText("Bot stopped");
  await expect(toast).toHaveCount(0, { timeout: 7000 });
  expect(await page.locator(".game-slot").boundingBox()).toEqual(boundsBefore);
});

test("native notification ownership preserves the viewport and ignores stale dismissals", async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 }); await page.goto("/");
  await page.evaluate(() => { (window as any).acceptNativeNotifications = true; (window as any).activateNativeClient(); });
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
  const controls = page.getByRole("navigation", { name: "Bot controls actions" });
  const bounds = await page.locator(".game-slot").boundingBox();
  const latest = () => page.evaluate(() => (window as any).nativeRequests.filter((r:any) => r.method === 'ui.notifications.sync').at(-1)?.params);
  await controls.getByRole("button", { name: "Start Bot", exact: true }).click();
  await expect.poll(async () => (await latest())?.notices[0]?.title).toBe("Bot started");
  const firstId = (await latest()).notices[0].id;
  await expect(page.locator(".chrome-toasts")).toHaveCount(0);
  await controls.getByRole("button", { name: "Stop Bot", exact: true }).click();
  await expect.poll(async () => (await latest())?.notices[0]?.title).toBe("Bot stopped");
  const secondId = (await latest()).notices[0].id;
  expect(secondId).not.toBe(firstId);
  await page.evaluate(id => (window as any).closeNativeNotification(id), firstId);
  expect((await latest()).notices[0].id).toBe(secondId);
  await page.evaluate(id => (window as any).closeNativeNotification(id), secondId);
  await expect.poll(async () => (await latest())?.notices.length).toBe(0);
  expect(await page.locator(".game-slot").boundingBox()).toEqual(bounds);
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true }).click();
  await expect(page.locator(".chrome-toasts")).toHaveCount(1);
});
