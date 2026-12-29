import { test, expect, type Page } from '@playwright/test';
import path from 'node:path';

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const id = '11111111-1111-4111-8111-111111111111';
    const snapshot: any = { version: '1.10.0', homeVisible: false, hideDeviceStats: true,
      windowState: 'Normal', activeSessionId: id, multiClientEnabled: false, canCreateClient: false,
      sessions: [{ id, title: 'Synthetic client', state: 'Ready', engine: 'FlashActiveX', isActive: true, isLoggedIn: true, loadProgress: 100, ping: null, botRunning: false, botName: 'Synthetic routine', botIndex: 0, commandCount: 4 }],
      activeBot: { running: false, name: 'Synthetic routine', index: 0, commandCount: 4, activeAction: null, runtime: '00:00:00' },
      update: {}, location: { available: false, cells: [], pads: [], cell: '', pad: '' }, options: {} };
    const editor: any = { sessionId: id, name: 'Synthetic routine', revision: '1', dirty: false, configuration: {
      $type: 'Grimoire.Botting.Configuration, Grimoire', Commands: { $type: 'List', $values: [
        { $type: 'Grimoire.Botting.Commands.Misc.CmdLabel, Grimoire', Name: 'Begin' },
        { $type: 'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire', Delay: 1000 },
        { $type: 'Grimoire.Botting.Commands.Combat.CmdAttack, Grimoire', Monster: '*' },
        { $type: 'Grimoire.Botting.Commands.Misc.CmdGotoLabel, Grimoire', Label: 'Begin' }
      ] }, Skills: { $values: [] }, Quests: { $values: [] }, Drops: { $values: ['Synthetic drop'] }, Boosts: { $values: [] }, Items: { $values: [] }, NotifyUponDrop: { $values: [] }, BotDelay: 1000, EnablePickup: true, Author: 'Synthetic', Description: 'Fixture' } };
    const host = window as any;
    host.nativeRequests = [];
    let sequence = 0;
    const publish = () => listeners.forEach(listener => listener({ data: { protocol: '1.0', event: 'app.stateChanged', sequence: ++sequence, payload: structuredClone(snapshot) } }));
    host.changeFixtureSession = (value: string | null) => { snapshot.activeSessionId = value; snapshot.sessions = value ? [{ ...snapshot.sessions[0], id: value }] : []; publish(); };
    host.failFixtureEdit = false;
    host.publishFixtureRunning = (running: boolean) => { snapshot.activeBot.running = running; publish(); };
    const channel = {
      addEventListener: (_type: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: any) => {
        host.nativeRequests.push(structuredClone(message));
        const reply = (result: unknown, error?: string) => queueMicrotask(() => listeners.forEach(listener => listener({ data: { protocol: '1.0', id: message.id, ok: !error, result: structuredClone(result), error: error ? { code: 'BOT_DOCUMENT_CHANGED', message: error } : undefined } })));
        const params = message.params;
        if (message.method === 'app.getBootstrap') return reply(snapshot);
        if (message.method === 'home.getState') return reply({ success: true, accounts: [], quickBots: [], quickBotsLoading: false });
        if (message.method === 'workspace.open') { snapshot.homeVisible = true; snapshot.workspace = params.workspace; publish(); return reply({ accepted: true }); }
        if (message.method === 'navigation.client' || message.method === 'navigation.home') { snapshot.homeVisible = message.method.endsWith('home'); snapshot.workspace = null; publish(); return reply({ accepted: true }); }
        if (message.method === 'bots.editor.catalog') return reply([{ type: 'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire', name: 'CmdDelay', group: 'Misc' }]);
        if (message.method === 'bots.editor.state') { editor.sessionId = snapshot.activeSessionId; return reply(editor); }
        if (message.method === 'bots.editor.apply') {
          if (host.failFixtureEdit || params.revision !== editor.revision) return reply(undefined, 'The bot changed in another window. Refresh before editing.');
          const commands = editor.configuration.Commands.$values;
          if (params.operation === 'replace') commands[params.index] = params.value;
          if (params.operation === 'duplicate') commands.splice(params.index + 1, 0, structuredClone(commands[params.index]));
          if (params.operation === 'remove') commands.splice(params.index, 1);
          if (params.operation === 'move') commands.splice(params.target, 0, commands.splice(params.index, 1)[0]);
          if (params.operation === 'insert') commands.splice(params.index, 0, { $type: params.type, Delay: 0 });
          if (params.operation === 'field') {
            if (editor.configuration[params.key]?.$values) editor.configuration[params.key].$values = params.value;
            else editor.configuration[params.key] = params.value;
          }
          editor.revision = String(Number(editor.revision) + 1); editor.dirty = true; return reply(editor);
        }
        if (message.method === 'bots.editor.load' || message.method === 'bots.editor.save') return reply(editor);
        if (message.method === 'bots.start' || message.method === 'bots.stop') { snapshot.activeBot.running = message.method.endsWith('start'); publish(); return reply({ accepted: true }); }
        return reply({ accepted: true });
      }
    };
    host.chrome = host.chrome ?? {}; host.chrome.webview = channel;
  });
  await page.route('**/Brand/**', route => route.fulfill({ path: path.resolve('../app/Resources/Brand', new URL(route.request().url()).pathname.split('/').at(-1)!) }));
  await page.clock.install();
});

async function ready(page: Page) { await page.goto('/'); await expect(page.getByRole('button', { name: 'Bot Manager', exact: true })).toBeVisible(); }
async function unlock(page: Page) { await page.keyboard.down('ControlLeft'); await page.clock.fastForward(10000); await page.keyboard.up('ControlLeft'); await expect(page.getByRole('button', { name: 'Bot Manager V2', exact: true })).toBeVisible(); }
async function open(page: Page) { await ready(page); await unlock(page); await page.getByRole('button', { name: 'Bot Manager V2', exact: true }).click(); await expect(page.getByRole('dialog', { name: /Bot Manager V2/ })).toBeVisible(); await expect(page.locator('.bot-v2-node')).toHaveCount(4); }

test('secret requires ten continuous seconds, resets on release and focus loss, and relocks after reload', async ({ page }) => {
  await page.clock.pauseAt(new Date(Date.now() + 1000));
  await ready(page);
  const entry = page.getByRole('button', { name: 'Bot Manager V2', exact: true });
  await expect(entry).toHaveCount(0);
  await page.keyboard.down('ControlLeft'); await page.clock.fastForward(9999); await expect(entry).toHaveCount(0);
  await page.keyboard.up('ControlLeft'); await page.clock.fastForward(1); await expect(entry).toHaveCount(0);
  await page.keyboard.down('ControlLeft'); await page.clock.fastForward(5000);
  await page.evaluate(() => window.dispatchEvent(new Event('blur'))); await page.clock.fastForward(10000); await page.keyboard.up('ControlLeft'); await expect(entry).toHaveCount(0);
  await unlock(page);
  const items = await page.locator('.side-tools button').evaluateAll(items => items.map(item => item.getAttribute('aria-label')));
  expect(items.indexOf('Bot Manager V2')).toBe(items.indexOf('Bot Manager') + 1);
  await page.reload(); await expect(entry).toHaveCount(0);
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`drawer layout and editing at 960×620 with ${colorScheme} OS colors`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 }); await page.emulateMedia({ colorScheme });
    await open(page);
    const drawer = page.getByRole('dialog', { name: /Bot Manager V2/ });
    const sidebar = await page.locator('.sidebar').boundingBox();
    await expect.poll(async () => (await drawer.boundingBox())?.x).toBe(sidebar!.x + sidebar!.width);
    const bounds = await drawer.boundingBox();
    expect(bounds!.x).toBe(sidebar!.x + sidebar!.width); expect(bounds!.y + bounds!.height).toBeLessThanOrEqual(592);
    expect(await drawer.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
    await expect(page.locator('.workspace')).toHaveAttribute('inert', '');
    for (const chrome of ['.sidebar', '.topbar', '.statusbar']) await expect(page.locator(chrome)).not.toHaveAttribute('inert');
    await expect(drawer.getByRole('heading', { name: /Bot Manager V2/ })).toHaveCount(0);
    await expect(drawer.getByText('Preview', { exact: true })).toHaveCount(0);
    await expect(drawer.locator('.vue-flow__attribution')).toHaveCount(0);
    await expect(drawer).toHaveCSS('backdrop-filter', /blur\(22px\)/);
    await expect(page.getByRole('button', { name: 'Close Bot Manager V2' })).toBeFocused();
    await page.getByRole('button', { name: 'List', exact: true }).click();
    await expect(page.locator('.bot-v2-command-list button').nth(1)).toContainText('Delay: 1000');
    await expect(page.locator('.bot-v2-command-list button').nth(2)).toContainText('Monster: *');
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/bot-manager-v2-list-${colorScheme}.png` });
    await page.locator('.bot-v2-command-list button').nth(1).click();
    await page.getByLabel('Delay', { exact: true }).fill('250');
    await page.getByRole('button', { name: 'Apply command' }).click();
    await expect(page.getByLabel('Delay', { exact: true })).toHaveValue('250');
    await page.getByRole('button', { name: 'Duplicate command' }).click();
    await expect(page.locator('.bot-v2-command-list button')).toHaveCount(5);
    await page.getByRole('button', { name: 'Remove command' }).click();
    await expect(page.locator('.bot-v2-command-list button')).toHaveCount(4);
    await page.getByRole('button', { name: 'Flow', exact: true }).click();
    await expect(page.locator('.bot-v2-node')).toHaveCount(4);
    const canvas = await page.locator('.bot-v2-canvas').boundingBox();
    await expect.poll(async () => (await page.locator('.bot-v2-node').first().boundingBox())!.x).toBeGreaterThan(canvas!.x + 8);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/bot-manager-v2-${colorScheme}.png` });
    await page.keyboard.press('Escape'); await expect(drawer).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Bot Manager V2', exact: true })).toBeFocused();
    expect(await page.evaluate(() => (window as any).nativeRequests.some((request: any) => request.method === 'bots.start'))).toBe(false);
  });
}

test('drafts require explicit apply or discard, stale edits show an error, and running bots lock editing', async ({ page }) => {
  await open(page);
  await page.getByLabel('Name', { exact: true }).fill('Changed');
  await page.keyboard.press('Escape');
  await expect(page.getByRole('alertdialog')).toBeVisible();
  await page.getByRole('button', { name: 'Keep editing' }).click();
  await page.evaluate(() => { (window as any).failFixtureEdit = true; });
  await page.getByRole('button', { name: 'Apply command' }).click();
  await expect(page.getByRole('alert')).toContainText('changed in another window');
  await expect(page.getByLabel('Name', { exact: true })).toHaveValue('Changed');
  await page.evaluate(() => (window as any).publishFixtureRunning(true));
  await expect(page.getByLabel('Name', { exact: true })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Save GBot', exact: true })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Stop', exact: true })).toBeEnabled();
  await page.getByRole('button', { name: 'Stop', exact: true }).click();
  await expect(page.getByLabel('Name', { exact: true })).toBeEnabled();
  await expect(page.getByLabel('Name', { exact: true })).toHaveValue('Changed');
});

test('list sections preserve object metadata, settings apply, and session removal clears the previous document', async ({ page }) => {
  await open(page);
  await page.getByRole('button', { name: 'Drops 1', exact: true }).click();
  await page.getByRole('button', { name: 'Add entry', exact: true }).click();
  await page.getByLabel('Item name', { exact: true }).nth(1).fill('Another synthetic drop');
  await page.getByRole('button', { name: 'Apply drops', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('Changes applied');
  await expect(page.getByLabel('Item name', { exact: true })).toHaveCount(2);
  await page.getByRole('button', { name: 'Settings', exact: true }).click();
  await page.getByLabel('Bot Delay', { exact: true }).fill('500');
  await page.getByLabel('Bot Delay', { exact: true }).locator('..').getByRole('button', { name: 'Apply', exact: true }).click();
  await expect(page.getByLabel('Bot Delay', { exact: true })).toHaveValue('500');
  await page.evaluate(() => (window as any).changeFixtureSession(null));
  await expect(page.getByRole('heading', { name: 'Choose a client to begin' })).toBeVisible();
  await expect(page.locator('.bot-v2-node')).toHaveCount(0);
});

test('command insertion reuses the catalog and run controls keep the drawer open', async ({ page }) => {
  await open(page);
  await page.getByRole('button', { name: 'Add command', exact: true }).click();
  await page.getByLabel('Command type').selectOption('Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire');
  await page.getByRole('button', { name: 'Insert after selection' }).click();
  await expect(page.getByLabel('Delay', { exact: true })).toHaveValue('0');
  await page.getByRole('button', { name: 'Start', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Stop', exact: true })).toBeVisible();
  await expect(page.getByRole('dialog', { name: /Bot Manager V2/ })).toBeVisible();
  await expect(page.locator('.workspace')).toHaveAttribute('inert', '');
  await page.getByRole('button', { name: 'Stop', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Start', exact: true })).toBeVisible();
  await expect(page.getByLabel('Delay', { exact: true })).toBeEnabled();
  const actions = await page.evaluate(() => (window as any).nativeRequests.filter((request: any) => request.method === 'bots.start' || request.method === 'bots.stop').map((request: any) => request.method));
  expect(actions).toEqual(['bots.start', 'bots.stop']);
});

test('shell controls remain clickable and navigation protects unapplied edits', async ({ page }) => {
  await page.setViewportSize({ width: 960, height: 620 });
  await open(page);
  await page.getByRole('button', { name: 'Maximize', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Bot Manager V2', exact: true })).toBeVisible();
  expect(await page.evaluate(() => (window as any).nativeRequests.some((request: any) => request.method === 'window.toggleMaximize'))).toBe(true);
  await page.locator('.sidebar').getByRole('button', { name: 'Start Bot', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Stop', exact: true })).toBeVisible();
  await page.locator('.sidebar').getByRole('button', { name: 'Stop Bot', exact: true }).click();
  await expect(page.getByLabel('Name', { exact: true })).toBeEnabled();
  await page.getByLabel('Name', { exact: true }).fill('Unapplied');
  await page.locator('.topbar').getByRole('button', { name: 'Tools', exact: true }).click();
  await expect(page.getByRole('alertdialog')).toBeVisible();
  await page.getByRole('button', { name: 'Keep editing', exact: true }).click();
  await expect(page.getByLabel('Name', { exact: true })).toHaveValue('Unapplied');
  await page.locator('.topbar').getByRole('button', { name: 'Tools', exact: true }).click();
  await page.getByRole('button', { name: 'Discard and continue', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Bot Manager V2', exact: true })).toHaveCount(0);
  await expect(page.getByRole('navigation', { name: 'Tools actions' })).toBeVisible();
});

test('footer and legacy sidebar tools close the drawer before opening their existing native action', async ({ page }) => {
  await open(page);
  await page.locator('.statusbar').getByRole('button', { name: 'Quick Load', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Bot Manager V2', exact: true })).toHaveCount(0);
  expect(await page.evaluate(() => (window as any).nativeRequests.some((request: any) => request.method === 'tools.open' && request.params.tool === 'quick-load'))).toBe(true);
  await page.getByRole('button', { name: 'Bot Manager V2', exact: true }).click();
  await expect(page.locator('.bot-v2-node')).toHaveCount(4);
  await page.locator('.sidebar').getByRole('button', { name: 'Bot Manager', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Bot Manager V2', exact: true })).toHaveCount(0);
  expect(await page.evaluate(() => (window as any).nativeRequests.some((request: any) => request.method === 'tools.open' && request.params.tool === 'bot-manager'))).toBe(true);
});

for (const colorScheme of ['dark', 'light'] as const) {
  test(`skill sets and safe-skill controls preserve legacy data at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 }); await page.emulateMedia({ colorScheme });
    await open(page);
    await page.getByRole('button', { name: 'Skills 0', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Add skill', exact: true })).toBeDisabled();
    await page.getByRole('button', { name: 'Add set', exact: true }).click();
    await page.getByLabel('Set name', { exact: true }).fill('Farming');
    await page.getByRole('button', { name: 'Add skill slot 1', exact: true }).click();
    await page.getByLabel('Skill type', { exact: true }).selectOption('1');
    await page.getByLabel('Resource', { exact: true }).selectOption('mp');
    await page.getByLabel('Threshold (%)', { exact: true }).fill('40');
    await page.getByRole('button', { name: 'Add skill slot 2', exact: true }).click();
    await page.locator('.bot-v2-skill-sequence > button').nth(1).click();
    await expect(page.getByLabel('Resource', { exact: true })).toHaveValue('mp');
    await expect(page.locator('.bot-v2-skill-sequence')).toContainText('Slot 1 · MP ≤ 40%');
    await page.getByRole('button', { name: 'Apply skills', exact: true }).click();
    await expect(page.getByRole('status')).toContainText('Changes applied');
    const value = await page.evaluate(() => (window as any).nativeRequests.filter((request: any) => request.method === 'bots.editor.apply' && request.params.key === 'Skills').at(-1).params.value);
    expect(value[0].Text).toBe('[FARMING]'); expect(value[0].Type).toBe(2);
    expect(value[1]).toMatchObject({ $type: 'Grimoire.Game.Data.Skill, Grimoire', Index: '1', Type: 1, SafeHp: false, SafeMp: true, SafePercentage: 40, ComparisonType: false });
    expect(value[2]).toMatchObject({ Index: '2', Type: 0 });
    expect(await page.locator('.bot-v2-drawer').evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/bot-manager-v2-skills-${colorScheme}.png` });
  });
}
