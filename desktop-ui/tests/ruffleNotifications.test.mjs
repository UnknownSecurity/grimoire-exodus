import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

const html = fs.readFileSync(new URL('../../app/Resources/Ruffle/index.html', import.meta.url), 'utf8');
function page({ direct = false, reject = false, lostAck = false, onBatch } = {}) {
  const batches = [], calls = [], tasks = [], events = new Map();
  let faults = 0;
  const host = {
      GetNotificationProtocol: () => JSON.stringify({ protocol: 1, maxEntries: 32, targetChars: 65536, maxEntryChars: 4194304 }),
      DispatchNotifications: json => {
        const batch = JSON.parse(json); batches.push(batch); calls.push('batch'); onBatch?.(context);
        if (lostAck) throw new Error('synthetic lost acknowledgement');
        return JSON.stringify({ protocol: 1, accepted: !reject, through: batch.first + batch.entries.length - 1 });
      },
      Dispatch: (name, json) => { calls.push(name); return name === 'modifyServers' ? 'unchanged synchronous result' : null; },
      ReportNotificationFailure: () => { faults++; }
  };
  const context = { performance: { now: () => 12 }, console: { log() {} }, queueMicrotask: fn => tasks.push(fn),
    window: { addEventListener: (name, fn) => events.set(name, fn), chrome: { webview: { hostObjects: { sync: { grimoire: host } } } } } };
  vm.createContext(context);
  vm.runInContext(html.match(/<script>([\s\S]*?)<\/script>/)[1]
    .replaceAll('__BASE_URL__', 'http://127.0.0.1/fixture/')
    .replace('__RUFFLE_DIAGNOSTICS__', '{}')
    .replace('__RUFFLE_VERSION__', '"0.7.1"')
    .replaceAll('__NOTIFICATION_CONFIG__', JSON.stringify({ protocol: direct ? 0 : 1, token: 'a'.repeat(32) })), context);
  return { context, batches, calls, tasks, events, get faults() { return faults; }, pump() { while (tasks.length) tasks.shift()(); } };
}

test('ordered bursts use one admission per 32 notifications with one pending flush task', () => {
  const fixture = page();
  for (let i = 0; i < 100; i++) fixture.context.window.packetFromServer(i);
  assert.equal(fixture.tasks.length, 1);
  assert.deepEqual(fixture.batches.map(batch => batch.entries.length), [32, 32, 32]);
  fixture.pump();
  assert.deepEqual(fixture.batches.map(batch => batch.first), [1, 33, 65, 97]);
  assert.deepEqual(fixture.batches.flatMap(batch => batch.entries.map(entry => JSON.parse(entry.args)[0])), Array.from({ length: 100 }, (_, i) => i));
});

test('flush barriers preserve synchronous return shapes and admit preceding notifications first', () => {
  const fixture = page();
  fixture.context.window.debug('before');
  assert.equal(fixture.context.window.modifyServers('synthetic'), 'unchanged synchronous result');
  fixture.context.window.debug('after'); fixture.context.window.progress(100);
  assert.deepEqual(fixture.calls, ['batch', 'modifyServers', 'batch', 'progress']);
  fixture.pump(); assert.equal(fixture.batches.length, 2);
});

test('character target splits batches and an existing-limit large entry is admitted alone', () => {
  const fixture = page();
  fixture.context.window.packet('x'.repeat(40000)); fixture.context.window.packet('y'.repeat(40000));
  fixture.context.window.packet('z'.repeat(100000)); fixture.pump();
  assert.deepEqual(fixture.batches.map(batch => batch.entries.length), [1, 1, 1]);
  assert.equal(fixture.faults, 0);
});

for (const options of [{ reject: true }, { lostAck: true }]) {
  test(`admission failure stops without retries or later delivery (${Object.keys(options)[0]})`, () => {
    const fixture = page(options);
    fixture.context.window.packet('private-input-marker'); fixture.pump();
    fixture.context.window.packet('later'); fixture.pump();
    assert.equal(fixture.batches.length, 1); assert.equal(fixture.faults, 1);
    assert.equal(fixture.calls.includes('packet'), false);
  });
}

test('oversize and re-entry fail closed; page teardown discards scheduled work', () => {
  const oversized = page();
  assert.throws(() => oversized.context.window.packet('x'.repeat(4194304)), /limit/);
  oversized.pump(); assert.equal(oversized.faults, 1); assert.equal(oversized.batches.length, 0);
  const reentrant = page({ onBatch: context => context.window.packet('nested') });
  reentrant.context.window.packet('outer'); reentrant.pump(); assert.equal(reentrant.faults, 1);
  const closed = page(); closed.context.window.packet('pending'); closed.events.get('pagehide')(); closed.pump();
  assert.equal(closed.batches.length, 0); assert.equal(closed.faults, 0);
});

test('direct diagnostics mode keeps each legacy dispatch and each page has an independent sequence', () => {
  const direct = page({ direct: true }); direct.context.window.packet(1); direct.context.window.packet(2); direct.pump();
  assert.deepEqual(direct.calls, ['packet', 'packet']); assert.equal(direct.batches.length, 0);
  const first = page(), second = page(); first.context.window.packet(1); second.context.window.packet(2); first.pump(); second.pump();
  assert.equal(first.batches[0].first, 1); assert.equal(second.batches[0].first, 1);
});
