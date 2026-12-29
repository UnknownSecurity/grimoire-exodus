import { test, expect } from '@playwright/test';

test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 368, height: 320 });
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const messages: any[] = [];
    let notices: any[] = [];
    const receive = () => listeners.forEach(listener => listener({ data: { kind: 'notices', notices } }));
    (window as any).nativeLayouts = messages;
    (window as any).setNativeNotices = (value: any[]) => { notices = value; receive(); };
    const host = window as any; host.chrome = host.chrome ?? {};
    host.chrome.webview = {
      addEventListener: (_: string, listener: typeof listeners[number]) => listeners.push(listener),
      postMessage: (message: any) => {
        messages.push(message);
        if (message.kind === 'close') { notices = notices.filter(notice => notice.id !== message.id); queueMicrotask(receive); }
      }
    };
  });
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`native popup reports the rounded cards and stops publishing idle geometry (${colorScheme})`, async ({ page }) => {
    await page.emulateMedia({ colorScheme }); await page.goto('/?notifications');
    await page.evaluate(() => (window as any).setNativeNotices([
      { id: 'one', title: 'First synthetic notice', description: 'Synthetic details', error: true, duration: 0 },
      { id: 'two', title: 'Second synthetic notice', description: '', error: false, duration: 0 }
    ]));
    await expect(page.locator('.st-card')).toHaveCount(2);
    await expect.poll(() => page.evaluate(() => (window as any).nativeLayouts.filter((m:any) => m.kind === 'layout').at(-1)?.cards.length)).toBe(2);
    const layout = await page.evaluate(() => (window as any).nativeLayouts.filter((m:any) => m.kind === 'layout').at(-1));
    expect(layout.viewportWidth).toBe(368);
    expect(layout.cards[0].radius).toBeGreaterThan(0);
    expect(layout.cards[1].y).toBeGreaterThan(layout.cards[0].y + layout.cards[0].height);
    await page.waitForTimeout(1100);
    const count = await page.evaluate(() => (window as any).nativeLayouts.length);
    await page.waitForTimeout(250);
    expect(await page.evaluate(() => (window as any).nativeLayouts.length)).toBe(count);
  });
}

test('native popup follows a swipe and removes the dismissed card from its outline', async ({ page }) => {
  await page.goto('/?notifications');
  await page.evaluate(() => (window as any).setNativeNotices([
    { id: 'one', title: 'Swipe this synthetic notice', description: '', error: false, duration: 0 }
  ]));
  const card = page.locator('.st-card'); await expect(card).toBeVisible();
  const rect = (await card.boundingBox())!;
  await page.mouse.move(rect.x + 80, rect.y + 20); await page.mouse.down();
  await page.mouse.move(rect.x + 80, rect.y + 90, { steps: 12 });
  await expect.poll(() => page.evaluate(() => (window as any).nativeLayouts.filter((m:any) => m.kind === 'layout').at(-1)?.cards[0]?.y)).toBeGreaterThan(rect.y + 10);
  await page.mouse.up();
  await expect(card).toHaveCount(0);
  await expect.poll(() => page.evaluate(() => (window as any).nativeLayouts.filter((m:any) => m.kind === 'layout').at(-1)?.cards.length)).toBe(0);
});
