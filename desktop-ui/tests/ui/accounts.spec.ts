import { test, expect } from "@playwright/test";
import path from "node:path";

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const loggedIn = !new URLSearchParams(location.search).has("logged-out");
    const support = { enabled: false, supportType: "requested", roomId: 12345, master: "Master", canSummon: false, hasCharacters: false,
      slots: Array.from({ length: 4 }, (_, index) => ({ index, accountId: null as string | null, enabled: false, canSummon: false, status: "EMPTY" })) };
    let accounts = Array.from({ length: 7 }, (_, index) => ({ id: `account-${index}`, label: index ? `Character ${index}` : "Master", username: `synthetic-${index}`, characterClass: "Test class", characterLevel: 100, active: index === 0 }));
    if (new URLSearchParams(location.search).has("long-label")) Object.assign(accounts[1], { label: "A long saved character label that would otherwise wrap over several lines", characterClass: "A long character class name that would otherwise wrap" });
    const saved = localStorage.getItem("test-accounts");
    if (saved) { const data = JSON.parse(saved); accounts = data.accounts; Object.assign(support, data.support); }
    else if (new URLSearchParams(location.search).has("migrated")) { Object.assign(support.slots[0], { accountId: "account-1", enabled: false, status: "DISABLED" }); support.roomId = 54321; support.supportType = "follow"; support.hasCharacters = true; }
    const makeSession = (id: string) => ({ id, title: "Master", engine: "FlashActiveX", isActive: true, supportControlled: false, isLoggedIn: loggedIn, state: "Ready", loadProgress: 100, botRunning: false, botName: "", botIndex: 0, commandCount: 0, ping: null });
    const snapshot = { version: "1.9.0", workspace: null as string | null, homeVisible: true, hideDeviceStats: true, windowState: "Normal", activeSessionId: "master", multiClientEnabled: false, canCreateClient: false,
      sessions: [makeSession("master")], accountsRuntime: [{ sessionId: "master", accountId: "account-0", username: "synthetic-0", loggedIn, active: true, support: false, master: true, state: "Ready" }], accountPreviews: {} as Record<string, string>,
      activeBot: { running: false, name: "Untitled Bot", index: 0, commandCount: 0, activeAction: null, runtime: "00:00:00" }, update: {}, location: { available: false }, options: {}, legionnaire: support };
    const host = window as unknown as { requests: { method: string; params: Record<string, unknown> }[]; rejectNext: boolean };
    snapshot.multiClientEnabled = new URLSearchParams(location.search).has("multi-client");
    (host as any).previewReplies = []; (host as any).delayPreviews = false;
    if (new URLSearchParams(location.search).has("no-master")) { snapshot.accountsRuntime = []; snapshot.sessions = []; }
    Object.assign(snapshot.accountsRuntime[0] ?? {}, { server: "Synthetic server", map: "training", room: "12345" });
    host.requests = []; host.rejectNext = false;
    const publish = () => { support.slots.forEach(slot => slot.canSummon = support.enabled && loggedIn && Boolean(slot.accountId) && slot.enabled); listeners.forEach(listener => listener({ data: { protocol: "1.0", event: "app.stateChanged", sequence: 1, payload: structuredClone(snapshot) } })); };
    (host as any).showGame=()=>{snapshot.homeVisible=false;snapshot.workspace=null;publish();};
    (host as any).setSupportOnline=(online:boolean)=>{support.canSummon=online&&support.slots.some(slot=>slot.enabled&&slot.accountId);publish();};
    Object.defineProperty(window, "chrome", { value: { webview: {
      addEventListener: (_: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (message: { id: string; method: string; params: Record<string, unknown> }) => {
        host.requests.push(message); let result: unknown = { accepted: true }; let failure = "";
        const params = message.params;
        if (message.method === "app.getBootstrap") result = snapshot;
        if (message.method === "home.getState") result = { success: true, accounts, quickBots: [], quickBotsLoading: false };
        if (message.method === "home.content.releases") result = { operationId: "releases" };
        if (message.method === "workspace.operation") result = { complete: true, result: { releases: [], source: "https://github.com/UnknownSecurity/grimoire-exodus/releases", fetchedAt: "", hasMore: false } };
        if (message.method === "workspace.open") { snapshot.workspace = String(params.workspace); snapshot.homeVisible = true; }
        if (message.method === "navigation.home") { snapshot.workspace = null; snapshot.homeVisible = true; }
        if(message.method==="sessions.activate") {
          const session=snapshot.sessions.find(session=>session.id===params.sessionId)!;
          if(!session.supportControlled){ snapshot.activeSessionId=session.id; snapshot.sessions.forEach(item=>item.isActive=item===session);snapshot.homeVisible=false; snapshot.workspace=null;}
        }
        if (message.method === "navigation.client") { snapshot.workspace = null; snapshot.homeVisible = false; }
        if (message.method === "accounts.previews") {
          for (const view of (params.viewports ?? []) as { accountId: string }[]) snapshot.accountPreviews[view.accountId] = "READY";
        } else if (message.method.startsWith("accounts.")) {
          if (host.rejectNext) { failure = "The account is unavailable. Refresh Accounts and try again."; host.rejectNext = false; }
          else {
            if (message.method === "accounts.edit") { const account = accounts.find(account => account.id === params.id)!; Object.assign(account, { label: params.label, username: params.username }); }
            if (message.method === "accounts.restart") Object.assign(snapshot.accountsRuntime.find(session => session.accountId === params.id)!, { loggedIn: false, restarting: true });
            if (message.method === "accounts.save") accounts.push({ id: `account-${accounts.length}`, label: String(params.label || params.username), username: String(params.username), characterClass: "Test class", characterLevel: 100, active: false });
            if (message.method === "accounts.support") {
              const current = support.slots.find(slot => slot.accountId === params.id);
              if (params.selected && !current) {
                const free = support.slots.find(slot => !slot.accountId);
                if (!free) failure = "Up to four accounts can support the master. Remove one before selecting another.";
                else Object.assign(free, { accountId: params.id, enabled: true, status: support.enabled ? loggedIn ? "IDLE" : "WAITING FOR MASTER" : "DISABLED" });
              }
              if (params.selected && current) Object.assign(current, { enabled:true, status:loggedIn?"IDLE":"WAITING FOR MASTER" });
              if (!params.selected && current) Object.assign(current, params.remove ? {accountId:null,enabled:false,status:"EMPTY"} : {enabled:false,status:"PAUSED"});
              const slot = support.slots.find(slot=>slot.accountId===params.id);
              if(loggedIn && slot) {
                const id = "support-"+params.id;
                if(!snapshot.sessions.some(session=>session.id===id)) {
                  snapshot.sessions.push({...makeSession(id),title:accounts.find(account=>account.id===params.id)!.label,isActive:false,supportControlled:slot.enabled&&support.enabled});
                  snapshot.accountsRuntime.push({sessionId:id,accountId:String(params.id),username:"synthetic",loggedIn:true,active:false,support:true,master:false,state:"Ready"});
                }
                const session=snapshot.sessions.find(session=>session.id===id)!;
                session.supportControlled=slot.enabled&&support.enabled;
                if(session.supportControlled) { snapshot.activeSessionId="master"; snapshot.sessions.forEach(session=>session.isActive=session.id==="master"); }
              }
            }
            if (message.method === "accounts.use") {
              const account = accounts.find(account => account.id === params.id)!;
              const slot = support.slots.find(slot => slot.accountId === account.id);
              if (slot) Object.assign(slot, { accountId: null, enabled: false, status: "EMPTY" });
              for (const session of snapshot.accountsRuntime) { session.master = false; session.active = false; }
              const existing = snapshot.accountsRuntime.find(session => session.accountId === account.id);
              const id = existing?.sessionId ?? `client-${account.id}`;
              if (existing) Object.assign(existing, { active: true, master: true });
              else {
                snapshot.accountsRuntime.push({ sessionId: id, accountId: account.id, username: account.username, loggedIn: true, active: true, support: false, master: true, state: "Ready" });
                snapshot.sessions.push({ ...makeSession(id), title: account.label, isLoggedIn: true });
              }
              snapshot.sessions.forEach(session => session.isActive = session.id === id);
              snapshot.activeSessionId = id; snapshot.workspace = null; snapshot.homeVisible = false; support.master = account.label;
            }
            if (message.method === "accounts.remove") accounts = accounts.filter(account => account.id !== params.id);
            if (message.method === "accounts.toggle") { const slot = support.slots[Number(params.index)]; slot.enabled = Boolean(params.enabled); slot.status = slot.enabled ? "IDLE" : "DISABLED"; }
            if (message.method === "accounts.configure") {
              Object.assign(support, params);
              if (support.enabled) snapshot.multiClientEnabled = true;
              support.slots.filter(slot => slot.accountId).forEach(slot => slot.status = support.enabled ? loggedIn ? "IDLE" : "WAITING FOR MASTER" : "DISABLED");
            }
            if (message.method === "accounts.recall") { support.supportType = "requested"; support.slots.filter(slot => slot.accountId).forEach(slot => slot.status = "IDLE"); }
            if (message.method === "accounts.summon") support.slots.filter(slot => slot.enabled && (!params.id || slot.accountId === params.id)).forEach(slot => slot.status = "SUPPORTING");
            support.hasCharacters = support.slots.some(slot => slot.accountId); support.canSummon = loggedIn && support.slots.some(slot=>slot.accountId&&slot.enabled);
            localStorage.setItem("test-accounts", JSON.stringify({ accounts, support }));
            result = { accounts, support };
          }
        }
        const reply = () => { listeners.forEach(listener => listener({ data: { protocol: "1.0", id: message.id, ok: !failure, result: structuredClone(result), error: failure ? { code: "TEST", message: failure } : undefined } })); publish(); };
        if (message.method === "accounts.previews" && (host as any).delayPreviews) (host as any).previewReplies.push(reply);
        else queueMicrotask(reply);
      }
    } } });
  });
});
test.beforeEach(async ({ page }) => {
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
});
async function openAccounts(page: import("@playwright/test").Page) {
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true }).click();
  await page.getByRole("navigation", { name: "Home actions" }).getByRole("button", { name: "Account Manager", exact: true }).click();
  await expect(page.getByRole("heading", { name: /^Account/ })).toBeVisible();
}
async function openLegionnaire(page: import("@playwright/test").Page) {
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
  await page.getByRole("navigation", { name: "Bot controls actions" }).getByRole("button", { name: "Legionnaire", exact: true }).click();
  await expect(page.getByRole("heading", { name: /^Legionnaire/ })).toBeVisible();
}

test("offline previous master does not prevent choosing any saved account", async ({page}) => {
  await page.goto("/?logged-out"); await openAccounts(page);
  await expect(page.getByRole("button", {name:"Use account",exact:true})).toHaveCount(4);
  await page.locator(".account-card").nth(2).getByRole("button",{name:"Use account",exact:true}).click();
  await openAccounts(page);
  await expect(page.getByRole("button",{name:"Use account",exact:true})).toHaveCount(3);
  for (const button of await page.getByRole("button", { name: "Use account", exact: true }).all()) await expect(button).toBeDisabled();
  await expect(page.locator(".account-card").nth(2).locator(".account-status")).toHaveText("ONLINE");
});
test("preview scrolling coalesces slow native updates and clips without resizing", async ({page}) => {
  await page.goto("/"); await openAccounts(page);
  await expect.poll(()=>page.evaluate(()=>(window as any).requests.filter((r:any)=>r.method==="accounts.previews").length)).toBeGreaterThan(0);
  await page.evaluate(()=>{ (window as any).delayPreviews=true; window.dispatchEvent(new Event("resize")); });
  // Change layout once to start an in-flight request, then scroll while its reply is delayed.
  await page.addStyleTag({content:".accounts-gallery { min-height:850px !important; grid-template-rows:minmax(850px,1fr) !important; flex-shrink:0; }"});
  await expect.poll(()=>page.evaluate(()=>(window as any).previewReplies.length)).toBe(1);
  await page.evaluate(async()=>{const panel=document.querySelector<HTMLElement>(".accounts-page")!; for(let i=1;i<=6;i++){panel.scrollTop=i*60;document.dispatchEvent(new Event("scroll"));await new Promise(requestAnimationFrame);}});
  expect(await page.evaluate(()=>(window as any).previewReplies.length)).toBe(1);
  await page.evaluate(()=>{const host=window as any;host.delayPreviews=false;host.previewReplies.splice(0).forEach((reply:()=>void)=>reply());});
  await expect.poll(()=>page.evaluate(()=>{const requests=(window as any).requests.filter((r:any)=>r.method==="accounts.previews");const view=requests.at(-1)?.params.viewports[0];const rect=document.querySelector(".account-preview")!.getBoundingClientRect();return Boolean(view&&view.contentY<0&&Math.abs(view.contentHeight-rect.height)<1&&Math.abs(view.contentY-(rect.y-view.y))<1);})).toBe(true);
});
for (const colorScheme of ["dark", "light"] as const) {
  test(`Home Account Manager gallery includes all saved characters at 960x620 (${colorScheme})`, async ({ page }, testInfo) => {
    await page.emulateMedia({ colorScheme }); await page.setViewportSize({ width: 960, height: 620 }); await page.goto("/");
    await expect(page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Legionnaire", exact: true })).toHaveCount(0);
    await expect(page.locator(".account-locker")).toHaveCount(0);
    const home = page.getByRole("navigation", { name: "Home actions" });
    const labels = await home.getByRole("button").evaluateAll(elements => elements.map(element => element.getAttribute("aria-label")));
    expect(labels).toEqual(["Release Notes", "Account Manager", "Bot Repository", "Releases", "Calendar", "FAQ"]);
    await openAccounts(page);
    await expect(page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true })).toHaveAttribute("aria-current", "page");
    await expect(page.locator(".account-card")).toHaveCount(4);
    await expect(page.locator(".account-preview")).toHaveCount(4);
    await expect(page.getByRole("button", { name: "Using account", exact: true })).toBeDisabled();
    await expect(page.getByRole("switch")).toHaveCount(0);
    expect(await page.locator(".account-card").evaluateAll(elements => new Set(elements.map(element => Math.round(element.getBoundingClientRect().top))).size)).toBe(1);
    for (const card of await page.locator(".account-card").all()) { const box = await card.boundingBox(); expect(box!.height).toBeGreaterThanOrEqual(300); expect(box!.x + box!.width).toBeLessThanOrEqual(960); expect(box!.y + box!.height).toBeLessThanOrEqual(590); }
    await page.getByRole("button", { name: "Next accounts" }).click();
    await expect(page.getByLabel("Character preview for Character 6", { exact: true })).toBeVisible();
    await expect.poll(() => page.evaluate(() => (window as unknown as { requests: { method: string; params: { viewports?: { accountId: string }[] } }[] }).requests.some(request => request.method === "accounts.previews" && request.params.viewports?.some(view => view.accountId === "account-6")))).toBe(true);
    expect(await page.locator(".accounts-page").evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    await page.screenshot({ path: testInfo.outputPath(`accounts-${colorScheme}.png`) });
  });
}
test("support selection is separate from saved accounts and stays capped at four", async ({ page }) => {
  await page.goto("/?logged-out"); await openLegionnaire(page);
  await page.getByRole("switch", { name: "Support enabled", exact: true }).click();
  await page.getByRole("button", { name: "Enable Support and multi-client", exact: true }).click();
  for (const index of [1, 2, 3]) await page.getByRole("switch", { name: `Support with Character ${index}`, exact: true }).check();
  await expect(page.locator(".account-status").nth(1)).toHaveText("WAITING FOR MASTER");
  await page.getByRole("button", { name: "Next accounts" }).click();
  await page.getByRole("switch", { name: "Support with Character 4", exact: true }).check();
  await page.getByRole("switch", { name: "Support with Character 5", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("Up to four accounts");
  await expect(page.getByRole("switch", { name: "Support with Character 5", exact: true })).not.toBeChecked();
  await expect(page.getByRole("heading", { name: /^Legionnaire/ })).toContainText("7 saved · 4/4 supporters");
  await page.reload(); await openLegionnaire(page);
  await expect(page.getByRole("heading", { name: /^Legionnaire/ })).toContainText("7 saved · 4/4 supporters");
});
test("Use account is available when there is no master and returns to the game", async ({ page }) => {
  await page.goto("/?no-master"); await openAccounts(page);
  const card = page.locator(".account-card").nth(1);
  await card.getByRole("button", { name: "Use account", exact: true }).click();
  await expect(page.getByRole("region", { name: "Account Manager", exact: true })).toHaveCount(0);
  await openAccounts(page);
  await expect(card.getByRole("button", { name: "Using account", exact: true })).toBeDisabled();
  await expect(page.getByRole("switch")).toHaveCount(0);
});
test("add and delete accounts share one page and pause native previews for dialogs", async ({ page }) => {
  await page.goto("/"); await openAccounts(page);
  await page.locator(".workbench-title").getByRole("button", { name: "Add account", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "Add account", exact: true });
  await dialog.getByLabel("Display name", { exact: true }).fill("New character");
  await dialog.getByLabel("AQW username", { exact: true }).fill("synthetic-new");
  await dialog.getByLabel("AQW password", { exact: true }).fill("synthetic-test-password");
  await expect.poll(() => page.evaluate(() => (window as unknown as { requests: { method: string; params: { paused?: boolean } }[] }).requests.some(request => request.method === "accounts.previews" && request.params.paused))).toBe(true);
  await dialog.getByRole("button", { name: "Save account", exact: true }).click();
  await expect(dialog).toHaveCount(0); await expect(page.getByLabel("Character preview for New character", { exact: true })).toBeVisible();
  await expect(page.getByRole("heading", { name: /^Account/ })).toContainText("8 saved");
  await page.getByRole("button", { name: "Delete New character", exact: true }).click();
  await page.getByRole("dialog", { name: "Delete account", exact: true }).getByRole("button", { name: "Delete account", exact: true }).click();
  await expect(page.getByRole("heading", { name: /^Account/ })).toContainText("7 saved");
});
test("existing support settings remain available in Legionnaire without re-adding credentials", async ({ page }) => {
  await page.goto("/?migrated"); await openLegionnaire(page);
  await expect(page.getByRole("switch", { name: "Support with Character 1", exact: true })).not.toBeChecked();
  await expect(page.getByRole("button", { name: "Unassign support for Character 1", exact: true })).toBeVisible();
  await expect(page.getByLabel("Support type")).toHaveValue("follow");
  await expect(page.getByRole("spinbutton", { name: "Yulgar room ID" })).toHaveValue("54321");
  await page.getByRole("spinbutton", { name: "Yulgar room ID" }).fill("77777");
  await page.getByRole("button", { name: "Apply room", exact: true }).click();
  await page.reload(); await openLegionnaire(page);
  await expect(page.getByRole("spinbutton", { name: "Yulgar room ID" })).toHaveValue("77777");
});

test("Support starts off and requires confirmation before enabling multi-client", async ({ page }) => {
  await page.goto("/"); await openLegionnaire(page);
  const toggle = page.getByRole("switch", { name: "Support enabled", exact: true });
  await expect(toggle).not.toBeChecked();
  await toggle.click();
  const confirmation = page.getByRole("dialog", { name: "Enable Support", exact: true });
  await expect(confirmation).toContainText("Multi-client mode will also be enabled");
  await confirmation.getByRole("button", { name: "Cancel", exact: true }).click();
  await expect(toggle).not.toBeChecked();
  await toggle.click();
  await confirmation.getByRole("button", { name: "Enable Support and multi-client", exact: true }).click();
  await expect(toggle).toBeChecked();
  expect(await page.evaluate(() => (window as any).requests.some((request: any) => request.method === "accounts.configure" && request.params.confirmedMultiClient === true))).toBe(true);
  await page.reload(); await openLegionnaire(page); await expect(toggle).toBeChecked();
});
test("single-client mode shows disabled Use buttons and accounts show scoped locations", async ({ page }) => {
  await page.goto("/"); await openAccounts(page);
  await expect(page.getByRole("button", { name: "Use account", exact: true })).toHaveCount(3);
  for (const button of await page.getByRole("button", { name: "Use account", exact: true }).all()) {
    await expect(button).toBeDisabled();
    await expect(button).toHaveAttribute("title", /Enable multi-client mode/);
  }
  await expect(page.getByLabel("Location for Master", { exact: true })).toContainText("Synthetic server");
  await expect(page.getByLabel("Location for Master", { exact: true })).toContainText("training · Room 12345");
  await expect(page.getByLabel("Location for Character 1", { exact: true })).toContainText("Offline");
  for (const card of await page.locator(".account-card").all()) {
    const outer = await card.boundingBox(); const preview = await card.locator(".account-preview").boundingBox();
    expect(outer!.width - preview!.width).toBeLessThanOrEqual(3);
  }
});

test("multi-client mode opens another saved account in a tab and reuses existing tabs", async ({ page }) => {
  await page.goto("/?multi-client"); await openAccounts(page);
  const second = page.locator(".account-card").nth(1);
  await expect(second.getByRole("button", { name: "Use account", exact: true })).toBeEnabled();
  await second.getByRole("button", { name: "Use account", exact: true }).click();
  const tabs = page.locator(".client-tabs");
  await expect(tabs.getByRole("button", { name: "Master", exact: true })).toBeVisible();
  await expect(tabs.getByRole("button", { name: "Character 1", exact: true })).toBeVisible();
  await openAccounts(page);
  await expect(page.locator(".account-status").nth(0)).toHaveText("ONLINE");
  await expect(page.locator(".account-status").nth(1)).toHaveText("ONLINE");
  await page.locator(".account-card").nth(0).getByRole("button", { name: "Use account", exact: true }).click();
  await expect(tabs.getByRole("button", { name: "Master", exact: true })).toHaveClass(/active/);
  expect(await page.evaluate(() => (window as any).requests.filter((request: any) => request.method === "accounts.use").length)).toBe(2);
  await expect(tabs.getByRole("button", { name: "Master", exact: true })).toHaveCount(1);
  await expect(tabs.getByRole("button", { name: "Character 1", exact: true })).toHaveCount(1);
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`preview heights stay aligned with long labels and account actions (${colorScheme})`, async ({ page }, testInfo) => {
    await page.emulateMedia({ colorScheme }); await page.setViewportSize({ width: 960, height: 620 });
    await page.goto("/?long-label"); await openAccounts(page);
    const previews = await page.locator(".account-preview").evaluateAll(elements => elements.map(element => {
      const rect = element.getBoundingClientRect(); return { top: rect.top, bottom: rect.bottom, height: rect.height };
    }));
    expect(new Set(previews.map(rect => rect.top)).size).toBe(1);
    expect(new Set(previews.map(rect => rect.bottom)).size).toBe(1);
    expect(previews[0].height).toBeGreaterThanOrEqual(120);
    for (const card of await page.locator(".account-card").all()) {
      const outer = await card.boundingBox(), action = await card.locator(".account-use").boundingBox();
      expect(action!.y + action!.height).toBeLessThanOrEqual(outer!.y + outer!.height);
    }
    await page.screenshot({ path: testInfo.outputPath(`account-preview-height-${colorScheme}.png`) });
  });
}
test("edit preserves an empty password and restart asks before logging out", async ({ page }) => {
  await page.goto("/"); await openAccounts(page);
  await page.getByRole("button", { name: "Edit Character 1", exact: true }).click();
  const edit = page.getByRole("dialog", { name: "Edit account", exact: true });
  await expect(edit.getByLabel("AQW password", { exact: true })).toHaveValue("");
  await edit.getByLabel("Display name", { exact: true }).fill("Corrected character");
  await edit.getByLabel("AQW username", { exact: true }).fill("synthetic-corrected");
  await edit.getByRole("button", { name: "Save account", exact: true }).click();
  await expect(page.getByRole("button", { name: "Edit Corrected character", exact: true })).toBeVisible();
  await expect(page.locator(".account-character strong").nth(1)).toHaveText("Corrected character");
  expect(await page.evaluate(() => (window as any).requests.some((request: any) => request.method === "accounts.edit" && request.params.id === "account-1" && request.params.password === ""))).toBe(true);
  await page.getByRole("button", { name: "Restart Master", exact: true }).click();
  const restart = page.getByRole("dialog", { name: "Restart account", exact: true });
  await expect(restart).toContainText("Log out");
  await restart.getByRole("button", { name: "Cancel", exact: true }).click();
  expect(await page.evaluate(() => (window as any).requests.some((request: any) => request.method === "accounts.restart"))).toBe(false);
  await page.getByRole("button", { name: "Restart Master", exact: true }).click();
  await restart.getByRole("button", { name: "Restart account", exact: true }).click();
  await expect(page.locator(".account-status").first()).toHaveText("RESTARTING");
});

test("selecting a supporter while Support is off requires acknowledgement", async ({ page }) => {
  await page.goto("/"); await openLegionnaire(page);
  const card = page.getByRole("switch", { name: "Support with Character 1", exact: true });
  await card.click();
  const confirmation = page.getByRole("dialog", { name: "Enable Support", exact: true });
  await expect(confirmation).toBeVisible();
  await confirmation.getByRole("button", { name: "Cancel", exact: true }).click();
  await expect(card).not.toBeChecked();
  await card.click();
  await confirmation.getByRole("button", { name: "Enable Support and multi-client", exact: true }).click();
  await expect(card).toBeChecked();
  await expect(page.getByRole("switch", { name: "Support enabled", exact: true })).toBeChecked();
});

test("supporter tabs lock, pause for manual control, and lock again on resume",async({page},testInfo)=>{
  await page.setViewportSize({width:960,height:620}); await page.goto("/"); await openLegionnaire(page);
  await page.getByRole("switch",{name:"Support with Character 1",exact:true}).click();
  await page.getByRole("button",{name:"Enable Support and multi-client",exact:true}).click();
  await expect(page.locator(".client-tabs")).toBeVisible();
  await page.screenshot({path:testInfo.outputPath("accounts-active-support.png")});
  const footer=await page.locator(".accounts-footer").boundingBox();
  expect(footer!.y+footer!.height).toBeLessThanOrEqual(590);
  for(const card of await page.locator(".account-card").all()){
    const outer=await card.boundingBox(), controls=await card.locator("footer").boundingBox();
    expect(controls!.y+controls!.height).toBeLessThanOrEqual(outer!.y+outer!.height);
  }
  await page.evaluate(()=>(window as any).showGame());
  const tab = page.locator(".client-tabs").getByRole("button",{name:"Character 1",exact:true});
  await expect(tab).toBeVisible(); await expect(tab).toBeDisabled();
  await expect(tab.locator(".tab-close")).toHaveCount(0);
  await expect(page.getByRole("button",{name:"Summon Legionnaire",exact:true})).toBeVisible();
  await openLegionnaire(page); await page.getByRole("switch",{name:"Support with Character 1",exact:true}).click();
  await expect(page.locator(".account-status").nth(1)).toHaveText("PAUSED");
  await expect(page.getByRole("button",{name:"Summon Legionnaire",exact:true})).toHaveCount(0);
  await page.evaluate(()=>(window as any).showGame()); await expect(tab).toBeEnabled(); await tab.click();
  expect(await page.locator(".client-tabs .client-tab").count()).toBe(2);
  await openLegionnaire(page); await page.getByRole("switch",{name:"Support with Character 1",exact:true}).click();
  await page.evaluate(()=>(window as any).showGame()); await expect(tab).toBeDisabled();
  await page.evaluate(()=>(window as any).setSupportOnline(false));
  await expect(page.getByRole("button",{name:"Summon Legionnaire",exact:true})).toHaveCount(0);
});


test("individual summon selects only that supporter and fresh retry setting persists", async ({page}) => {
  await page.setViewportSize({width:960,height:620}); await page.goto("/"); await openLegionnaire(page);
  await page.getByRole("switch",{name:"Support with Character 1",exact:true}).click();
  await page.getByRole("button",{name:"Enable Support and multi-client",exact:true}).click();
  await page.getByRole("switch",{name:"Support with Character 2",exact:true}).click();
  await page.getByRole("button",{name:"Summon Character 1",exact:true}).click();
  await expect(page.locator(".account-card").nth(1).locator(".account-status")).toHaveText("SUPPORTING");
  await expect(page.locator(".account-card").nth(2).locator(".account-status")).toHaveText("IDLE");
  await expect(page.getByRole("button",{name:"Summon Master",exact:true})).toBeDisabled();
  const retries=page.getByRole("checkbox",{name:"Fresh join retries",exact:true});
  await retries.uncheck(); await page.reload(); await openLegionnaire(page); await expect(retries).not.toBeChecked();
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`Account and Legionnaire keep separate actions and share saved characters (${colorScheme})`, async ({ page }, testInfo) => {
    await page.emulateMedia({ colorScheme }); await page.setViewportSize({ width: 960, height: 620 });
    await page.goto("/"); await openAccounts(page);
    await expect(page.getByRole("button", { name: "Edit Character 1", exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Delete Character 1", exact: true })).toBeVisible();
    await expect(page.getByRole("switch")).toHaveCount(0);
    await expect(page.getByText("Fresh join retries", { exact: true })).toHaveCount(0);
    await expect(page.getByRole("button", { name: /Summon|Yulgar/ })).toHaveCount(0);
    await page.getByRole("button", { name: "Edit Character 1", exact: true }).click();
    await page.getByLabel("Display name", { exact: true }).fill("Shared character");
    await page.getByRole("button", { name: "Save account", exact: true }).click();
    expect(await page.evaluate(() => (window as any).requests.filter((r: any) => ["accounts.configure", "accounts.support", "accounts.summon", "accounts.recall"].includes(r.method)))).toHaveLength(0);
    await openLegionnaire(page);
    const bots = page.getByRole("navigation", { name: "Bot controls actions" });
    await expect(bots.getByRole("button", { name: "Account Manager", exact: true })).toHaveCount(0);
    await expect(bots.getByRole("button", { name: "Bot Repository", exact: true })).toHaveCount(0);
    await expect(page.getByLabel("Character preview for Shared character", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: /^(Add account|Edit |Delete |Use account)/ })).toHaveCount(0);
    await expect(page.getByRole("switch", { name: "Support with Master", exact: true })).toBeDisabled();
    for (const card of await page.locator(".account-card").all()) {
      const box = await card.boundingBox(); expect(box!.height).toBeGreaterThanOrEqual(300); expect(box!.y + box!.height).toBeLessThanOrEqual(590);
    }
    expect(await page.locator(".account-card").evaluateAll(elements => new Set(elements.map(element => Math.round(element.getBoundingClientRect().top))).size)).toBe(1);
    await page.screenshot({ path: testInfo.outputPath(`legionnaire-${colorScheme}.png`) });
    await page.getByRole("button", { name: "Manage accounts", exact: true }).click();
    await expect(page.getByRole("heading", { name: /^Account/ })).toBeVisible();
    await expect(page.getByRole("button", { name: "Edit Shared character", exact: true })).toBeVisible();
    await page.getByRole("navigation", { name: "Home actions" }).getByRole("button", { name: "Release Notes", exact: true }).click();
    await expect(page.getByRole("heading", { name: /^Account/ })).toHaveCount(0);
    await expect(page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true })).toHaveAttribute("aria-current", "page");
  });
}

test("Tools contains all former packet actions with unchanged native identifiers", async ({ page }) => {
  await page.goto("/");
  const main = page.getByRole("navigation", { name: "Main navigation" });
  await expect(main.getByRole("button", { name: "Packets", exact: true })).toHaveCount(0);
  await main.getByRole("button", { name: "Tools", exact: true }).click();
  const tools = page.getByRole("navigation", { name: "Tools actions" });
  for (const [name, id] of [["Packet Logger", "packet-logger"], ["Packet Spammer", "packet-spammer"], ["Packet Tamperer", "packet-tamperer"]]) {
    await tools.getByRole("button", { name, exact: true }).click();
    expect(await page.evaluate(id => (window as any).requests.some((r: any) => r.method === "tools.open" && r.params.tool === id), id)).toBe(true);
  }
  await expect(tools.getByRole("button", { name: "Fast Travels", exact: true })).toBeEnabled();
});
