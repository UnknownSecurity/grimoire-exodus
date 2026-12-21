import { test, expect } from "@playwright/test";
import path from "node:path";

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    const listeners: ((event: { data: unknown }) => void)[] = [];
    const signedOut = { success: true, authenticated: false, displayName: "", role: "", canSelfPublish: false, message: "", code: "" };
    const fixture = { id: 'draft-1', bot_id: 'bot-1', version: 1, title: 'Synthetic utility bot', description: 'A synthetic description for layout verification.', category: 'utility', license: 'CC-BY-4.0', author_name: 'FixtureAuthor', status: 'draft', review_note: '', sha256: 'a'.repeat(64), command_count: 1, warnings: [] as string[],own:false,vote_count:3,upvoted:false,contributor_id:'3036f739-b15d-47fd-bd30-8d88661a03ad',contributor_points:8 };
    const host = { state: { ...signedOut }, hold: false, holdVote:false, holdValidation:false, invalidBot:false, paginate:false, failNext: false, failRepository: false, requests: [] as string[], calls: [] as any[], passwordReceived: false, drafts: [] as any[], queue: [{ ...fixture, id: 'pending-1', status: 'pending', own: false }], published: [{ ...fixture, id: 'approved-1', status: 'approved' }] };
    (window as any).repositoryHost = host;
    const operations = new Map<string, unknown>();
    const snapshot = { version: "1.9.0", workspace: null as string | null, homeVisible: true, hideDeviceStats: true,
      windowState: "Normal", activeSessionId: null, multiClientEnabled: false, canCreateClient: false, sessions: [],
      activeBot: { running: false, name: "Untitled Bot", index: 0, commandCount: 0, runtime: "00:00:00" },
      update: {}, location: { cells: [], pads: [] }, options: {} };
    let sequence = 0;
    const channel = {
      addEventListener: (_: string, listener: (event: { data: unknown }) => void) => listeners.push(listener),
      postMessage: (request: { id: string; method: string; params: Record<string, any> }) => {
        host.requests.push(request.method);
        if(request.method.startsWith('repository.')&&!request.method.startsWith('repository.auth.'))host.calls.push({method:request.method,params:structuredClone(request.params)});
        let result: unknown = { accepted: true };
        if (request.method === "app.getBootstrap") result = structuredClone(snapshot);
        if (request.method === "home.getState") result = { success: true, accounts: [], quickBots: [], quickBotsLoading: false };
        if (request.method === "home.content.releases") result = { operationId: "feed" };
        if (request.method === "workspace.open") Object.assign(snapshot, { workspace: request.params.workspace, homeVisible: true });
        if (request.method === "navigation.home") Object.assign(snapshot, { workspace: null, homeVisible: true });
        if (request.method.startsWith("repository.auth.")) {
          const action = request.method.split(".").at(-1);
          const id = `repo-${++sequence}`;
          let reply = { ...host.state };
          if (host.failNext) {
            reply = { ...signedOut, success: false, code: "UNAVAILABLE", message: "Could not connect to the repository. Check your connection and try again." };
            host.failNext = false;
          } else if (action === "login" || action === "register") {
            host.passwordReceived = Boolean(request.params.password);
            delete request.params.password;
            host.state = { ...signedOut, authenticated: true, displayName: "PreviewContributor", role: "contributor" };
            reply = { ...host.state };
          } else if (action === "logout") { host.state = { ...signedOut }; reply = { ...signedOut }; }
          operations.set(id, reply); result = { operationId: id };
        }
        else if(request.method.startsWith('repository.')) {
          result={success:true};
          switch(request.method){
            case 'repository.catalog': result={success:true,data:{bots:request.params.cursor?[{...fixture,id:'page-2',title:'Second page bot',status:'approved'}]:host.published,page:0,hasMore:host.paginate&&!request.params.cursor,nextCursor:host.paginate&&!request.params.cursor?'cursor-2':null}};break;
            case 'repository.mine': result={success:true,data:{submissions:host.drafts,page:0,hasMore:false}};break;
            case 'repository.review.queue': result={success:true,data:{submissions:host.queue,page:0,hasMore:false}};break;
            case 'repository.file.choose':result={success:true,name:'synthetic.gbot',commands:1};break;
            case 'repository.submission.create':host.drafts=[{...fixture,...request.params,id:'draft-1',status:'draft'}];break;
            case 'repository.submission.edit':Object.assign(host.drafts[0],request.params);break;
            case 'repository.submission.submit':host.drafts[0].status='pending';break;
            case 'repository.submission.withdraw':{const item=host.drafts.find(row=>row.id===request.params.id)!;item.status='withdrawn';item.expires_at=new Date(Date.now()+7*86400000).toISOString();item.published=false;item.contributor_points=0;host.published=[];break;}
            case 'repository.submission.delete':{if(!host.failRepository){host.drafts=host.drafts.filter(row=>row.id!==request.params.id);result={success:true,data:{deleted:true,storagePending:false}};}break;}
            case 'repository.submission.publish':host.drafts[0].status='approved';host.drafts[0].published=true;break;
            case 'repository.submission.validate':{const id='validate-'+(++sequence);operations.set(id,host.invalidBot?{success:false,message:'GBot loading or serialization failed.'}:{success:true,data:{valid:true,commands:1,checks:['File integrity','Safe loading','Serialization round trip']}});result={operationId:id};break;}
            case 'repository.submission.preview':result={success:true,data:{content:'{"Commands":[{"$type":"Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire","Delay":321}],"BotDelay":1000,"Description":"Synthetic preview instructions"}',sha256:fixture.sha256}};break;
            case 'repository.review.decide':host.queue=[];break;
            case 'repository.bot.download':result={success:true,saved:true};break;
            case 'repository.contributor.profile':result={success:true,data:request.params.id?{id:fixture.contributor_id,displayName:fixture.author_name,points:host.published[0].contributor_points,own:false,publishedBots:1,upvotesReceived:host.published[0].vote_count,publicationPoints:5,upvotePoints:host.published[0].vote_count}:{id:'b9be716a-8d5b-4cef-b70a-6b5654c79512',displayName:host.state.displayName,points:0,own:true,publishedBots:0,upvotesReceived:0,publicationPoints:0,upvotePoints:0}};break;
            case 'repository.bot.upvote':case 'repository.bot.unvote':{
              const item=host.published.find(row=>row.bot_id===request.params.id)!;
              if(host.failRepository)break;
              const adding=request.method==='repository.bot.upvote';
              if(adding!==item.upvoted){const delta=adding?1:-1;item.upvoted=adding;item.vote_count+=delta;item.contributor_points+=delta;}
              const id='vote-'+(++sequence);operations.set(id,{success:true,data:{voteCount:item.vote_count,upvoted:item.upvoted,contributorId:item.contributor_id,contributorPoints:item.contributor_points}});result={operationId:id};break;
            }
          }
          if(host.failRepository){host.failRepository=false;result={success:false,message:'Repository unavailable. Please retry.'};}
        }
        if (request.method === "workspace.operation") result = request.params.operationId === "feed"
          ? { complete: true, result: { releases: [] } }
          : { complete: !host.hold&&!(host.holdValidation&&request.params.operationId.startsWith('validate-'))&&!(host.holdVote&&request.params.operationId.startsWith('vote-')), result: host.hold ? undefined : operations.get(request.params.operationId) };
        queueMicrotask(() => {
          listeners.forEach(listener => listener({ data: { protocol: "1.0", id: request.id, ok: true, result:structuredClone(result) } }));
          if (request.method.startsWith("navigation.") || request.method === "workspace.open")
            listeners.forEach(listener => listener({ data: { protocol: "1.0", event: "app.stateChanged", sequence: 1, payload: structuredClone(snapshot) } }));
        });
      }
    };
    window.chrome = window.chrome ?? {};
    window.chrome.webview = channel;
  });
  await page.route("**/Brand/**", route => route.fulfill({ path: path.resolve("../app/Resources/Brand", new URL(route.request().url()).pathname.split("/").at(-1)!) }));
  await page.route("**/Home/images/**", route => route.abort());
});

for (const colorScheme of ["dark", "light"] as const) {
  test(`repository registration and native session lifecycle at 960×620 (${colorScheme})`, async ({ page }) => {
    await page.setViewportSize({ width: 960, height: 620 }); await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
    const repository = page.locator(".bot-repository");
    await expect(repository.getByText("Coming soon", { exact: true })).toHaveCount(0);
    await expect(page.getByLabel("Email", { exact: true })).toBeEnabled();
    await page.getByRole("button", { name: "Register", exact: true }).click();
    await expect(page.locator("#repository-username-note")).toHaveText("Choose a username different from your in-game name to protect your privacy.");
    await page.getByLabel("Username", { exact: true }).fill("PreviewContributor");
    await page.getByLabel("Email", { exact: true }).fill("synthetic@example.test");
    await page.getByLabel("Password", { exact: true }).fill("Synthetic-pass-123");
    await page.getByLabel("Confirm password", { exact: true }).fill("Mismatch-pass-123");
    await expect(page.getByRole("button", { name: "Create account", exact: true })).toBeDisabled();
    await page.getByLabel("Confirm password", { exact: true }).fill("Synthetic-pass-123");
    const submit = page.getByRole("button", { name: "Create account", exact: true });
    await expect(submit).toBeEnabled();
    await page.locator("#repository-title").click();
    await page.screenshot({ path: `../.tools/ui-validation-artifacts/repository-register-active-${colorScheme}.png` });
    await page.evaluate(() => { (window as any).repositoryHost.hold = true; });
    await submit.click(); await expect(page.getByRole("button", { name: "Connecting…", exact: true })).toBeDisabled();
    await expect(page.getByLabel("Email", { exact: true })).toBeDisabled();
    await expect(page.getByLabel("Password", { exact: true })).toHaveValue("");
    await page.evaluate(() => { (window as any).repositoryHost.hold = false; });
    await expect(page.locator('.repository-account')).toContainText('PreviewContributor');
    expect(await page.evaluate(() => (window as any).repositoryHost.passwordReceived)).toBe(true);
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Home", exact: true }).click();
    await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
    await expect(page.locator('.repository-account')).toContainText('PreviewContributor');
    await page.getByRole("button", { name: "Sign out", exact: true }).click();
    await expect(page.getByLabel("Email", { exact: true })).toBeEnabled();
    expect(await repository.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
    const requests = await page.evaluate(() => (window as any).repositoryHost.requests as string[]);
    expect(requests).toContain("repository.auth.register"); expect(requests).toContain("repository.auth.logout");
  });
}

test("repository connection failure can be retried and login preserves no password", async ({ page }) => {
  await page.goto("/");
  await page.evaluate(() => { (window as any).repositoryHost.failNext = true; });
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("button", { name: "Bots", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("Could not connect");
  await page.getByRole("button", { name: "Retry connection", exact: true }).click();
  await expect(page.getByRole("alert")).toHaveCount(0);
  await page.getByLabel("Email", { exact: true }).fill("synthetic@example.test");
  await page.getByLabel("Password", { exact: true }).fill("Synthetic-pass-123");
  await page.evaluate(() => { (window as any).repositoryHost.failNext = true; });
  await page.getByRole("button", { name: "Log in", exact: true }).last().click();
  await expect(page.getByRole("alert")).toContainText("Could not connect");
  await expect(page.getByLabel("Password", { exact: true })).toHaveValue("");
  await page.getByLabel("Password", { exact: true }).fill("Synthetic-pass-123");
  await page.getByRole("button", { name: "Log in", exact: true }).last().click();
  await expect(page.locator('.repository-account')).toContainText('PreviewContributor');
});

async function openRepository(page: import('@playwright/test').Page, role='contributor') {
  await page.setViewportSize({width:960,height:620});await page.goto('/');
  await page.evaluate(role=>Object.assign((window as any).repositoryHost.state,{success:true,authenticated:true,displayName:'FixtureContributor',role}),role);
  await page.getByRole('navigation',{name:'Main navigation'}).getByRole('button',{name:'Bots',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Discover community bots',exact:true})).toBeVisible();
}
for(const colorScheme of ['dark','light'] as const) {
  test(`catalog, filters and native download at 960×620 (${colorScheme})`,async({page})=>{
    await page.emulateMedia({colorScheme});await openRepository(page);
    await expect(page.getByRole('heading',{name:'Synthetic utility bot'})).toBeVisible();
    await expect(page.getByRole('button',{name:'Review queue',exact:true})).toHaveCount(0);
    await page.getByLabel('Search bots',{exact:true}).fill('utility');await page.getByRole('button',{name:'Search',exact:true}).click();
    await page.getByLabel('Filter by category').selectOption('utility');
    expect(await page.evaluate(()=>(window as any).repositoryHost.calls.some((c:any)=>c.method==='repository.catalog'&&c.params.query==='utility'&&c.params.category==='utility'))).toBe(true);
    await page.getByRole('button',{name:'Download',exact:true}).click();await expect(page.locator('.repo-notice')).toContainText('GBot saved');
    await page.screenshot({path:`../.tools/ui-validation-artifacts/repository-catalog-${colorScheme}.png`});
    expect(await page.locator('.repository-workspace').evaluate(el=>el.scrollWidth<=el.clientWidth)).toBe(true);
    await page.evaluate(()=>(window as any).repositoryHost.failRepository=true);
    await page.getByRole('button',{name:'Refresh',exact:true}).click();await expect(page.getByRole('alert')).toContainText('Repository unavailable');
    await page.getByRole('button',{name:'Refresh',exact:true}).click();await expect(page.getByRole('alert')).toHaveCount(0);
  });
}
test('upload declaration, draft management and pending lock',async({page})=>{
  await openRepository(page);await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await expect(page.getByRole('heading',{name:'No matching submissions'})).toBeVisible();
  await page.getByRole('button',{name:'Upload GBot',exact:true}).click();
  await expect(page.getByLabel('License',{exact:true})).toHaveCount(0);
  await page.getByLabel('Title',{exact:true}).fill('Synthetic draft');await page.getByLabel('Description',{exact:true}).fill('Synthetic instructions for the test.');
  await page.getByRole('button',{name:'Choose .gbot file',exact:true}).click();
  await expect(page.getByRole('button',{name:'Save draft',exact:true})).toBeDisabled();
  await page.getByRole('checkbox').check();
  await page.screenshot({path:'../.tools/ui-validation-artifacts/repository-upload.png'});
  await page.getByRole('button',{name:'Save draft',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Synthetic draft'})).toBeVisible();
  await page.getByRole('button',{name:'Edit',exact:true}).click();await page.getByLabel('Title',{exact:true}).fill('Synthetic revised draft');
  await page.getByRole('button',{name:'Save draft',exact:true}).click();
  await page.getByRole('button',{name:'Submit for review',exact:true}).click();
  await expect(page.locator('.repo-badge')).toHaveText('Pending review');
  await expect(page.getByRole('button',{name:'Edit',exact:true})).toHaveCount(0);
  await expect(page.locator('.repo-notice')).toContainText('stays private until approved');
});
test('moderator preview and explicit approval; own submissions cannot be reviewed',async({page})=>{
  await openRepository(page,'moderator');await page.getByRole('button',{name:'Review queue',exact:true}).click();
  await page.getByRole('button',{name:'Inspect & review',exact:true}).click();
  await expect(page.getByText('Synthetic preview instructions',{exact:true})).toBeVisible();
  await page.getByRole('button',{name:'Commands 1',exact:true}).click();
  await expect(page.locator('.command-sequence')).toContainText('Delay');
  await page.getByRole('button',{name:'View JSON',exact:true}).click();
  await expect(page.getByLabel('GBot JSON')).toContainText('Delay');
  await page.getByRole('button',{name:'Overview',exact:true}).click();
  await expect(page.getByRole('button',{name:'Approve and publish',exact:true})).toBeDisabled();
  await page.getByLabel('Review note',{exact:true}).fill('Reviewed synthetic commands.');
  await page.screenshot({path:'../.tools/ui-validation-artifacts/repository-review.png'});
  await page.getByRole('button',{name:'Approve and publish',exact:true}).click();
  await expect(page.locator('.repo-notice')).toContainText('Approved and published');
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.queue=[{...h.published[0],id:'own',status:'pending',own:true}];});
  await page.getByRole('button',{name:'Refresh',exact:true}).click();await page.getByRole('button',{name:'Inspect & review',exact:true}).click();
  await page.getByLabel('Review note',{exact:true}).fill('Cannot approve my own submission.');
  await expect(page.getByRole('button',{name:'Approve and publish',exact:true})).toBeDisabled();
  await expect(page.getByRole('button',{name:'Reject submission',exact:true})).toBeDisabled();
  await expect(page.getByText('Another moderator must review your own submission.')).toBeVisible();
});

test('cursor navigation and submission filters reset the page',async({page})=>{
  await openRepository(page);
  await page.evaluate(()=>(window as any).repositoryHost.paginate=true);
  await page.getByRole('button',{name:'Refresh',exact:true}).click();
  await page.getByRole('button',{name:'Next page',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Second page bot'})).toBeVisible();
  await expect(page.locator('.repo-pagination')).toContainText('Page 2');
  await page.getByRole('button',{name:'Previous page',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Synthetic utility bot'})).toBeVisible();
  await page.getByLabel('Sort bots').selectOption('oldest');await page.getByLabel('Bots per page').selectOption('48');
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await page.getByLabel('Filter by status').selectOption('pending');
  expect(await page.evaluate(()=>(window as any).repositoryHost.calls.some((call:any)=>call.method==='repository.mine'&&call.params.status==='pending'&&call.params.limit===48&&!call.params.cursor))).toBe(true);
});

test('Thought Line follows validation and stops submission when checks fail',async({page})=>{
  await openRepository(page);await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts=[{...h.published[0],id:'draft-1',status:'draft'}];h.holdValidation=true;});
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await page.getByRole('button',{name:'Submit for review',exact:true}).click();
  await expect(page.locator('.thought-line.working')).toBeVisible();
  await expect(page.getByRole('button',{name:'Submit for review',exact:true})).toBeDisabled();
  expect(await page.evaluate(()=>(window as any).repositoryHost.requests.includes('repository.submission.submit'))).toBe(false);
  await page.screenshot({path:'../.tools/ui-validation-artifacts/repository-validation-working.png'});
  await page.evaluate(()=>(window as any).repositoryHost.holdValidation=false);
  await expect(page.locator('.repo-badge')).toHaveText('Pending review');
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts[0].status='draft';h.invalidBot=true;h.requests=[];});
  await page.getByRole('button',{name:'Refresh',exact:true}).click();await page.getByRole('button',{name:'Submit for review',exact:true}).click();
  await expect(page.locator('.thought-line.failed')).toBeVisible();
  await expect(page.getByRole('alert')).toContainText('serialization failed');
  expect(await page.evaluate(()=>(window as any).repositoryHost.requests.includes('repository.submission.submit'))).toBe(false);
});

test('direct publish button requires the explicit owner capability',async({page})=>{
  await openRepository(page,'administrator');
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts=[{...h.published[0],id:'draft-1',status:'draft'}];});
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await expect(page.getByRole('button',{name:'Publish bot',exact:true})).toHaveCount(0);
  await expect(page.getByRole('button',{name:'Submit for review',exact:true})).toBeVisible();
  await page.getByRole('navigation',{name:'Main navigation'}).getByRole('button',{name:'Home',exact:true}).click();
  await page.evaluate(()=>(window as any).repositoryHost.state.canSelfPublish=true);
  await page.getByRole('navigation',{name:'Main navigation'}).getByRole('button',{name:'Bots',exact:true}).click();
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await page.getByRole('button',{name:'Publish bot',exact:true}).click();
  await expect(page.locator('.repo-notice')).toContainText('now available in Discover');
  const requests=await page.evaluate(()=>(window as any).repositoryHost.requests as string[]);
  expect(requests.indexOf('repository.submission.validate')).toBeLessThan(requests.indexOf('repository.submission.publish'));
});

for(const colorScheme of ['dark','light'] as const){
  test(`upvotes and contributor profiles at 960×620 (${colorScheme})`,async({page})=>{
    await page.emulateMedia({colorScheme});await openRepository(page);
    const upvote=page.getByRole('button',{name:'Upvote Synthetic utility bot',exact:true});
    await expect(upvote).toContainText('3');await upvote.click();
    const remove=page.getByRole('button',{name:'Remove upvote from Synthetic utility bot',exact:true});
    await expect(remove).toHaveAttribute('aria-pressed','true');await expect(remove).toContainText('4');
    await expect(page.locator('.repo-author-link')).toContainText('9 points');
    await page.screenshot({path:`../.tools/ui-validation-artifacts/repository-votes-${colorScheme}.png`});
    await page.getByRole('button',{name:'View contributor profile for FixtureAuthor',exact:true}).click();
    await expect(page.getByRole('heading',{name:'FixtureAuthor',exact:true})).toBeVisible();
    await expect(page.getByRole('heading',{name:'Contribution Points',exact:true})).toBeVisible();
    await expect(page.locator('.contributor-points strong')).toHaveText('9');
    await expect(page.locator('.contribution-breakdown')).toContainText('+5 per bot');
    await page.screenshot({path:`../.tools/ui-validation-artifacts/contributor-profile-${colorScheme}.png`});
    expect(await page.locator('.contributor-profile').evaluate(el=>el.scrollWidth<=el.clientWidth)).toBe(true);
    await page.getByRole('button',{name:'Back',exact:true}).click();await remove.click();
    await expect(upvote).toHaveAttribute('aria-pressed','false');await expect(upvote).toContainText('3');
    await page.getByRole('button',{name:'Your contributor profile',exact:true}).click();
    await expect(page.getByRole('heading',{name:'FixtureContributor',exact:true})).toBeVisible();
    await expect(page.locator('.contributor-points strong')).toHaveText('0');
  });
}

test('upvote failure preserves state and pending votes reject duplicate clicks',async({page})=>{
  await openRepository(page);
  await page.evaluate(()=>(window as any).repositoryHost.failRepository=true);
  const button=page.getByRole('button',{name:'Upvote Synthetic utility bot',exact:true});await button.click();
  await expect(page.getByRole('alert')).toContainText('Repository unavailable');
  await expect(button).toHaveAttribute('aria-pressed','false');await expect(button).toContainText('3');
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.requests=[];h.holdVote=true;});
  await button.click();await expect(button).toBeDisabled();
  await button.evaluate(el=>el.dispatchEvent(new MouseEvent('click',{bubbles:true})));
  expect(await page.evaluate(()=>(window as any).repositoryHost.requests.filter((method:string)=>method==='repository.bot.upvote').length)).toBe(1);
  await expect(button).toContainText('3');
  await page.evaluate(()=>(window as any).repositoryHost.holdVote=false);
  await expect(page.getByRole('button',{name:'Remove upvote from Synthetic utility bot',exact:true})).toContainText('4');
});

test('self-upvoting is disabled even for the designated administrator',async({page})=>{
  await openRepository(page,'administrator');
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.state.canSelfPublish=true;h.published[0].own=true;});
  await page.getByRole('button',{name:'Refresh',exact:true}).click();
  const button=page.getByRole('button',{name:'Upvote Synthetic utility bot',exact:true});
  await expect(button).toBeDisabled();await expect(button).toHaveAttribute('title','You cannot upvote your own bot.');
  await expect(button).toContainText('3');
  expect(await page.evaluate(()=>(window as any).repositoryHost.requests.includes('repository.bot.upvote'))).toBe(false);
});

test('draft expiry and withdrawal consequences are visible',async({page})=>{
  await openRepository(page);
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts=[{...h.published[0],id:'draft-1',status:'draft',expires_at:new Date(Date.now()+7*86400000).toISOString()}];});
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await expect(page.locator('.repo-expiry')).toContainText('Auto-deletes');
  await expect(page.getByText('Drafts and withdrawn submissions are automatically deleted after seven days.',{exact:true})).toBeVisible();
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts[0].status='approved';h.drafts[0].published=true;h.drafts[0].expires_at=null;});
  await page.getByRole('button',{name:'Refresh',exact:true}).click();
  let confirmation='';page.once('dialog',async dialog=>{confirmation=dialog.message();await dialog.accept();});
  await page.getByRole('button',{name:'Withdraw',exact:true}).click();
  await expect(page.locator('.repo-badge')).toHaveText('Withdrawn');
  expect(confirmation).toContain('Contribution Points removed');expect(confirmation).toContain('deleted after seven days');
  await expect(page.locator('.repo-notice')).toContainText('automatically deleted after seven days');
  await expect(page.locator('.repo-expiry')).toBeVisible();
});

test('delete is restricted to drafts and withdrawn submissions and requires confirmation',async({page})=>{
  await openRepository(page);
  await page.evaluate(()=>{const h=(window as any).repositoryHost;h.drafts=['draft','withdrawn','pending','approved','rejected'].map((status,index)=>({...h.published[0],id:'version-'+index,status,title:'Synthetic '+status,published:status==='approved'}));});
  await page.getByRole('button',{name:'My submissions',exact:true}).click();
  await expect(page.getByRole('button',{name:'Delete',exact:true})).toHaveCount(2);
  await page.screenshot({path:'../.tools/ui-validation-artifacts/repository-delete-960x620.png'});
  const draft=page.locator('.repo-item').filter({has:page.getByRole('heading',{name:'Synthetic draft',exact:true})});
  page.once('dialog',dialog=>dialog.dismiss());
  await draft.getByRole('button',{name:'Delete',exact:true}).click();
  expect(await page.evaluate(()=>(window as any).repositoryHost.requests.includes('repository.submission.delete'))).toBe(false);
  await expect(draft).toBeVisible();
  await page.evaluate(()=>(window as any).repositoryHost.failRepository=true);
  page.once('dialog',dialog=>dialog.accept());
  await draft.getByRole('button',{name:'Delete',exact:true}).click();
  await expect(page.locator('.repo-notice.error')).toContainText('Repository unavailable');
  await expect(draft).toBeVisible();
  page.once('dialog',async dialog=>{expect(dialog.message()).toContain('cannot be undone');await dialog.accept();});
  await draft.getByRole('button',{name:'Delete',exact:true}).click();
  await expect(draft).toHaveCount(0);
  await expect(page.locator('.repo-notice')).toHaveText('Submission and uploaded file deleted.');
  const withdrawn=page.locator('.repo-item').filter({has:page.getByRole('heading',{name:'Synthetic withdrawn',exact:true})});
  page.once('dialog',dialog=>dialog.accept());
  await withdrawn.getByRole('button',{name:'Delete',exact:true}).click();
  await expect(withdrawn).toHaveCount(0);
  await expect(page.locator('.repo-item')).toHaveCount(3);
});
