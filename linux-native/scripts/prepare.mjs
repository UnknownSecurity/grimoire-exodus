import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const generated = path.join(root, 'linux-native/generated');
await fs.mkdir(generated, { recursive: true });
const digest = bytes => createHash('sha256').update(bytes).digest('hex').toUpperCase();
const catalog = JSON.parse(await fs.readFile(path.join(root, 'app/Runtime/RufflePackages.json'), 'utf8'));
const runtime = catalog.packages.find(item => item.version === catalog.defaultVersion);
if (!runtime || !/^\d+\.\d+\.\d+$/.test(runtime.version)) throw new Error('Invalid pinned Ruffle selection.');
await fs.mkdir(path.join(generated, 'runtime/ruffle'), { recursive: true });
const missing = [];
for (const [name, expected] of Object.entries(runtime.files)) {
  if (!/^[\w.-]+$/.test(name) || name.includes('..') || !/^[A-F0-9]{64}$/.test(expected)) throw new Error('Invalid runtime member.');
  try {
    const bytes = await fs.readFile(path.join(root, 'app/Runtime/Ruffle', name));
    if (digest(bytes) !== expected) throw new Error('Runtime member hash mismatch.');
    await fs.writeFile(path.join(generated, 'runtime/ruffle', name), bytes);
  } catch (error) { if (error.code === 'ENOENT') missing.push(name); else throw error; }
}
if (missing.length) {
  const cache = path.join(root, '.tools/native-linux/ruffle');
  await fs.mkdir(cache, { recursive: true });
  if (runtime.url !== `https://registry.npmjs.org/@ruffle-rs/ruffle/-/ruffle-${runtime.version}.tgz`) throw new Error('Untrusted runtime URL.');
  const response = await fetch(runtime.url, { redirect: 'error', signal: AbortSignal.timeout(60000) });
  if (!response.ok) throw new Error('Pinned Ruffle download failed.');
  const bytes = Buffer.from(await response.arrayBuffer());
  if (digest(bytes) !== runtime.archiveSha256) throw new Error('Pinned Ruffle archive hash mismatch.');
  const archive = path.join(cache, 'runtime.tgz');
  await fs.writeFile(archive, bytes);
  const extract = spawnSync('tar', ['-xzf', archive, '-C', cache, ...missing.map(name => `package/${name}`)], { stdio: 'inherit' });
  if (extract.status !== 0) throw new Error('Runtime extraction failed.');
  for (const name of missing) {
    const content = await fs.readFile(path.join(cache, 'package', name));
    if (digest(content) !== runtime.files[name]) throw new Error('Extracted runtime member hash mismatch.');
    await fs.writeFile(path.join(generated, 'runtime/ruffle', name), content);
  }
}
const buildScript = await fs.readFile(path.join(root, 'exodus.ps1'), 'utf8');
const swfHash = /\$script:DesktopSwfHash\s*=\s*"([A-F0-9]{64})"/.exec(buildScript)?.[1];
const swf = await fs.readFile(path.join(root, 'game-client/grimoire-exodus.swf'));
if (!swfHash || digest(swf) !== swfHash) throw new Error('Game bridge hash mismatch.');
await fs.writeFile(path.join(generated, 'runtime/client.swf'), swf);
const sourceTemplate=await fs.readFile(path.join(root, 'app/Resources/Ruffle/index.html'), 'utf8');
if(!sourceTemplate.includes('const host = () => window.chrome.webview.hostObjects.sync.grimoire;'))
  throw new Error('Review the native adapter after a Windows Ruffle host change.');
const template = sourceTemplate
  .replace('const host = () => window.chrome.webview.hostObjects.sync.grimoire;', 'const host = () => ({Dispatch:(name,args)=>window.parent.grimoireNative.game.dispatch(__NATIVE_SESSION__,name,args)});')
  .replaceAll('__RUFFLE_DIAGNOSTICS__', '{}').replaceAll('__RUFFLE_VERSION__', JSON.stringify(runtime.version))
  .replaceAll('__NOTIFICATION_CONFIG__', '{protocol:0}');
await fs.writeFile(path.join(generated, 'runtime/game-template.html'), template);
for (const [source, target] of [['app/Resources/Brand','brand'], ['app/Resources/Home/images','home-images']]) {
  await fs.mkdir(path.join(generated, target), { recursive: true });
  for (const entry of await fs.readdir(path.join(root, source), { withFileTypes: true })) {
    if (entry.isFile() && /\.(png|jpg|svg|woff2)$/i.test(entry.name))
      await fs.copyFile(path.join(root, source, entry.name), path.join(generated, target, entry.name));
  }
}
const nativeRoot=path.join(root,'linux-native');
const sourceLock=JSON.parse(await fs.readFile(path.join(root,'desktop-ui/package-lock.json'),'utf8'));
const sourcePackage=JSON.parse(await fs.readFile(path.join(root,'desktop-ui/package.json'),'utf8'));
const nativePackage=JSON.parse(await fs.readFile(path.join(nativeRoot,'package.json'),'utf8'));
for(const name of [...Object.keys(sourcePackage.dependencies),'vite','@vitejs/plugin-vue','typescript','vue-tsc'])
  if(nativePackage.devDependencies[name]!==sourceLock.packages[`node_modules/${name}`]?.version)
    throw new Error(`Update the native frontend pin to match desktop-ui: ${name}`);
const licenses=path.join(generated,'licenses');await fs.mkdir(licenses,{recursive:true});
await fs.copyFile(path.join(root,'LICENSE'),path.join(licenses,'Grimoire-Exodus-LICENSE'));
for(const name of ['VueBits.LICENSE.txt','MotionVue.LICENSE.txt','Monaco.LICENSE.txt','Markdown.LICENSES.txt'])
  await fs.copyFile(path.join(root,'app/Resources/ThirdParty',name),path.join(licenses,name));
const notices=[];
for(const name of Object.keys(sourcePackage.dependencies)){
  const packageDirectory=path.join(nativeRoot,'node_modules',name);
  const metadata=JSON.parse(await fs.readFile(path.join(packageDirectory,'package.json'),'utf8'));
  notices.push({name,version:metadata.version,license:metadata.license});
  for(const entry of await fs.readdir(packageDirectory,{withFileTypes:true}))
    if(entry.isFile()&&/^(LICENSE|LICENCE|NOTICE|COPYING)(\.|$)/i.test(entry.name))
      await fs.copyFile(path.join(packageDirectory,entry.name),path.join(licenses,name.replaceAll('/','--')+'--'+entry.name));
}
await fs.writeFile(path.join(licenses,'frontend-dependencies.json'),JSON.stringify(notices,null,2));
const uiSource=path.join(generated,'ui-source');
await fs.mkdir(uiSource,{recursive:true});
await fs.cp(path.join(root,'desktop-ui/src'),path.join(uiSource,'src'),{recursive:true});
const appSource=path.join(uiSource,'src/App.vue');
const appTemplate=await fs.readFile(appSource,'utf8');
const navAnchor='<nav class="top-routes" aria-label="Main navigation">';
if(!appTemplate.includes(navAnchor))throw new Error('Review the native launch button after a Vue navigation change.');
await fs.copyFile(path.join(nativeRoot,'ui/NativeBots.vue'),path.join(uiSource,'src/components/NativeBots.vue'));
await fs.copyFile(path.join(nativeRoot,'ui/NativePlugins.vue'),path.join(uiSource,'src/components/NativePlugins.vue'));
await fs.writeFile(appSource,appTemplate.replace(navAnchor,navAnchor+'<button type="button" aria-label="Open AQW" @click="selectRoute(\'client\')">Open AQW</button><button type="button" aria-label="Native bot engine" @click="nativeBotsOpen=true">Engine</button><button type="button" aria-label="Native plugins" @click="nativePluginsOpen=true">DLLs</button>')
  .replace('<small>AQW Bot Manager</small>','<small>Native Linux preview</small>')
  .replace('async function openTool(tool: string) {','async function openTool(tool: string) { if(tool === "plugin-manager"){nativePluginsOpen.value=true;return;} if(tool === "bot-manager" || tool === "quick-load"){nativeBotsOpen.value=true;return;}')
  .replace('</script>','const NativeBots=defineAsyncComponent(()=>import("./components/NativeBots.vue"));\nconst NativePlugins=defineAsyncComponent(()=>import("./components/NativePlugins.vue"));\nconst nativeBotsOpen=ref(false),nativePluginsOpen=ref(false);\n</script>')
  .replace('</WarmTooltipGroup>','<NativeBots v-if="nativeBotsOpen" @close="nativeBotsOpen=false" /><NativePlugins v-if="nativePluginsOpen" @close="nativePluginsOpen=false" /></WarmTooltipGroup>'));
await fs.mkdir(path.join(generated,'examples'),{recursive:true});
await fs.copyFile(path.join(root,'examples/plugins/BotRunMonitor.cs'),path.join(generated,'examples/BotRunMonitor.cs'));
for(const name of ['index.html','tsconfig.json'])await fs.copyFile(path.join(root,'desktop-ui',name),path.join(uiSource,name));
await fs.writeFile(path.join(uiSource,'vite.config.mjs'),"import {defineConfig} from 'vite';import vue from '@vitejs/plugin-vue';export default defineConfig({base:'./',plugins:[vue()]});");
const typecheck=spawnSync(process.execPath,[path.join(nativeRoot,'node_modules/vue-tsc/bin/vue-tsc.js'),'--noEmit','-p',path.join(uiSource,'tsconfig.json')],{stdio:'inherit'});
if(typecheck.status!==0)throw new Error('Native Vue type checking failed.');
const vite = path.join(nativeRoot, 'node_modules/vite/bin/vite.js');
const result = spawnSync(process.execPath, [vite, 'build',uiSource,'--outDir', path.join(generated,'shell'), '--emptyOutDir'], { stdio: 'inherit' });
if (result.status !== 0) throw new Error('Native Vue build failed. Install linux-native dependencies first.');
const index = path.join(generated,'shell/index.html');
await fs.writeFile(index, (await fs.readFile(index,'utf8')).replace('<head>', '<head><script src="./native-shell-bridge.js"></script>'));
await fs.writeFile(path.join(generated,'shell/native-shell-bridge.js'), 'window.chrome=window.chrome||{};window.chrome.webview=window.grimoireNative.shell;const nativeStyle=document.createElement("style");nativeStyle.textContent=".topbar{-webkit-app-region:drag}.topbar button,.topbar a,.topbar input,.topbar .engine-badge{-webkit-app-region:no-drag}";document.head.appendChild(nativeStyle);');
await fs.writeFile(path.join(generated,'runtime/identity.json'), JSON.stringify({version:runtime.version,swfSha256:swfHash,files:runtime.files},null,2));
console.log('Prepared isolated Vue, verified Ruffle, and game bridge assets. Windows outputs were not written.');
