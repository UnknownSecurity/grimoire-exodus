import test from 'node:test';
import assert from 'node:assert/strict';

const timers = new Map();
const sent = [];
let receive;
let nextTimer = 0;
const events = new Map();
globalThis.window = {
  addEventListener: (type, listener) => events.set(type, listener),
  chrome: { webview: { addEventListener: (_type, listener) => { receive = listener; }, postMessage: value => sent.push(value) } },
  setTimeout: callback => { const id = ++nextTimer; timers.set(id, callback); return id; },
  clearTimeout: id => timers.delete(id)
};
const { bridge, BridgeRequestError } = await import('../src/bridge.ts');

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

function answer(id, result = {}) { receive({ data: { protocol: '1.0', id, ok: true, result } }); }

test('count admission includes modal requests and releases every completed slot', async () => {
  const start = sent.length;
  const pending = Array.from({ length: 64 }, () => bridge.request('plugins.export'));
  assert.equal(sent.length - start, 64);
  await assert.rejects(bridge.request('plugins.export'), error => error instanceof BridgeRequestError && error.code === 'UI_BUSY' && error.retryable);
  assert.equal(sent.length - start, 64, 'Rejected work must not cross into native code');
  for (const message of sent.slice(start)) answer(message.id);
  await Promise.all(pending);
  const next = bridge.request('plugins.export'); answer(sent.at(-1).id); await next;
  assert.equal(timers.size, 0);
});

test('character admission and individual-message bounds reject before sending', async () => {
  const start = sent.length;
  const pending = Array.from({ length: 8 }, () => bridge.request('plugins.export', { synthetic: 'x'.repeat(250000) }));
  await assert.rejects(bridge.request('plugins.export', { synthetic: 'x'.repeat(150000) }), error => error.code === 'UI_BUSY');
  await assert.rejects(bridge.request('plugins.export', { synthetic: 'x'.repeat(262144) }), error => error.code === 'REQUEST_TOO_LARGE');
  assert.equal(sent.length - start, 8);
  for (const message of sent.slice(start)) answer(message.id);
  await Promise.all(pending);
});

test('send/encoding failures release budgets and host overload errors retain their code', async () => {
  const send = window.chrome.webview.postMessage;
  window.chrome.webview.postMessage = () => { throw new Error('synthetic transport failure'); };
  await assert.rejects(bridge.request('plugins.export'), error => error.code === 'TRANSPORT_FAILED');
  window.chrome.webview.postMessage = send;
  const circular = {}; circular.self = circular;
  await assert.rejects(bridge.request('plugins.export', circular), error => error.code === 'INVALID_REQUEST');
  const pending = bridge.request('plugins.export');
  const rejected = assert.rejects(pending, error => error instanceof Error && error.code === 'UI_BUSY' && error.retryable);
  receive({ data: { protocol: '1.0', id: sent.at(-1).id, ok: false, error: { code: 'UI_BUSY', message: 'Try again.', retryable: true } } });
  await rejected;
  assert.equal(timers.size, 0);
});

test('timeouts release character budgets and a late reply cannot resolve a newer request', async () => {
  const pending = bridge.request('app.getBootstrap'); const oldId = sent.at(-1).id;
  const rejected = assert.rejects(pending, error => error.code === 'REQUEST_TIMEOUT');
  timers.values().next().value(); await rejected;
  const next = bridge.request('plugins.export'); const nextId = sent.at(-1).id;
  answer(oldId, { stale: true }); answer(nextId, { fresh: true });
  assert.deepEqual(await next, { fresh: true });
});

test('page teardown rejects outstanding requests without admitting later work', async () => {
  const pending = bridge.request('plugins.export');
  const rejected = assert.rejects(pending, error => error.code === 'UI_UNAVAILABLE');
  events.get('pagehide')(); await rejected;
  assert.equal(timers.size, 0); assert.equal(bridge.available, false);
  const count = sent.length;
  await assert.rejects(bridge.request('plugins.export'), /not available/);
  assert.equal(sent.length, count);
});
