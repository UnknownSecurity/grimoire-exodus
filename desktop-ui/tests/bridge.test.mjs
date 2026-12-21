import test from 'node:test';
import assert from 'node:assert/strict';

const timers = new Map();
const sent = [];
let receive;
let nextTimer = 0;
globalThis.window = {
  chrome: { webview: { addEventListener: (_type, listener) => { receive = listener; }, postMessage: value => sent.push(value) } },
  setTimeout: callback => { const id = ++nextTimer; timers.set(id, callback); return id; },
  clearTimeout: id => timers.delete(id)
};
const { bridge } = await import('../src/bridge.ts');

test('native file export waits for dismissal and resolves its actual result', async () => {
  const pending = bridge.request('plugins.export', { buildId: 'built' });
  assert.equal(timers.size, 0, 'A native picker must not time out while its user is choosing a destination');
  receive({ data: { protocol: '1.0', id: sent.at(-1).id, ok: true, result: { exported: true } } });
  assert.deepEqual(await pending, { exported: true });
});
test('ordinary asynchronous requests still expire if the host stops answering', async () => {
  const pending = bridge.request('plugins.buildStatus', { buildId: 'built' });
  assert.equal(timers.size, 1);
  const rejected = assert.rejects(pending, /did not answer/);
  timers.values().next().value();
  timers.clear();
  await rejected;
});
