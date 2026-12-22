import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

const html = fs.readFileSync(new URL('../../app/Resources/Ruffle/index.html', import.meta.url), 'utf8');
function page(options, announcement, version = '0.7.1') {
  const dispatched = [], logged = [];
  let start, loaded;
  const api = { load: async config => { loaded = config; context.console.log(announcement); } };
  const context = {
    console: { log: (...args) => logged.push(args) },
    document: { getElementById: () => ({ appendChild() {} }) },
    window: {
      chrome: { webview: { hostObjects: { sync: { grimoire: { Dispatch: (name, data) => dispatched.push({name, data}) } } } } },
      RufflePlayer: { newest: () => ({ createPlayer: () => ({ ruffle: () => api }) }) },
      addEventListener: (_event, handler) => { start = handler; }
    }
  };
  const originalLog = context.console.log;
  vm.createContext(context);
  vm.runInContext(html.match(/<script>([\s\S]*?)<\/script>/)[1]
    .replaceAll('__BASE_URL__', 'http://127.0.0.1/fixture/')
    .replace('__RUFFLE_DIAGNOSTICS__', JSON.stringify(options))
    .replace('__RUFFLE_VERSION__', JSON.stringify(version)), context);
  return { start, dispatched, logged, originalLog, context, get loaded() { return loaded; } };
}

test('Ruffle diagnostic options reach both configuration layers and observe actual fallback', async () => {
  const fixture = page({ preferredRenderer: 'webgpu', quality: 'high' },
    '%cNew Ruffle instance created (Version: 0.7.1 | WebAssembly extensions: ON | Used renderer: wgpu-webgl)');
  await fixture.start();
  assert.equal(fixture.loaded.preferredRenderer, 'webgpu');
  assert.equal(fixture.loaded.quality, 'high');
  assert.equal(fixture.context.window.RufflePlayer.config.quality, 'high');
  const observation = fixture.dispatched.find(event => event.name === 'rendererReady');
  assert.equal(JSON.parse(JSON.parse(observation.data)[0]).renderer, 'wgpu-webgl');
  assert.equal(fixture.context.console.log, fixture.originalLog);
  assert.equal(fixture.logged.length, 1);
});

test('Automatic omits overrides and unrecognized console contents are never exported', async () => {
  const fixture = page({}, 'private-console-marker');
  await fixture.start();
  assert.equal(Object.hasOwn(fixture.loaded, 'preferredRenderer'), false);
  assert.equal(Object.hasOwn(fixture.loaded, 'quality'), false);
  assert.equal(fixture.dispatched.some(event => event.name === 'rendererReady'), false);
  assert.equal(JSON.stringify(fixture.dispatched).includes('private-console-marker'), false);
  assert.equal(fixture.context.console.log, fixture.originalLog);
});

test('candidate observations require the exact selected pinned runtime version', async () => {
  const announcement = '%cNew Ruffle instance created (Version: 0.8.0 | WebAssembly extensions: ON | Used renderer: wgpu-webgl)';
  const candidate = page({}, announcement, '0.8.0');
  await candidate.start();
  const observation = candidate.dispatched.find(event => event.name === 'rendererReady');
  assert.equal(JSON.parse(JSON.parse(observation.data)[0]).source, 'ruffle-0.8.0-startup');
  const mismatch = page({}, announcement, '0.7.1');
  await mismatch.start();
  assert.equal(mismatch.dispatched.some(event => event.name === 'rendererReady'), false);
});
