import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { createInterface } from "node:readline";
import path from "node:path";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StreamableHTTPClientTransport } from "@modelcontextprotocol/sdk/client/streamableHttp.js";

const executable = process.argv[2];
if (!executable) throw new Error("Pass the test host executable.");
const host = spawn(executable, process.argv[3] ? [process.argv[3]] : [], { cwd: path.dirname(executable), windowsHide: true, stdio: ["pipe", "pipe", "pipe"] });
const pending = new Map();
let readyResolve, readyReject, sequence = 0, step = "host startup";
const ready = new Promise((resolve, reject) => { readyResolve = resolve; readyReject = reject; });
const exited = new Promise(resolve => host.once("exit", resolve));
const timeout = setTimeout(() => { readyReject(new Error("Host startup timed out.")); host.kill(); }, 20000);
const lines = createInterface({ input: host.stdout });
lines.on("line", line => {
  try {
    const message = JSON.parse(line);
    if (message.fatal) { readyReject(new Error("Host failed.")); for (const request of pending.values()) request.reject(new Error("Host failed.")); return; }
    if (message.ready) { clearTimeout(timeout); readyResolve(message); return; }
    pending.get(message.id)?.resolve(message); pending.delete(message.id);
  } catch { readyReject(new Error("Unexpected host output.")); }
});
// No child output is echoed: the startup message carries an ephemeral credential
// exclusively over this private process pipe. Diagnostics below contain step names.
host.stderr.resume();
host.on("error", readyReject);
host.on("exit", () => {
  readyReject(new Error("Host exited."));
  for (const request of pending.values()) request.reject(new Error("Host exited."));
});
function command(action) {
  const id = ++sequence;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    host.stdin.write(JSON.stringify({ id, action }) + "\n");
  });
}
async function waitState(predicate) {
  const deadline = Date.now() + 5000;
  for (;;) {
    const state = await command("state");
    if (predicate(state)) return state;
    if (Date.now() >= deadline) throw new Error("State deadline exceeded.");
    await new Promise(resolve => setTimeout(resolve, 25));
  }
}

let client, transport;
const trace = [];
const called = new Set();
async function connect(endpoint, token) {
  client = new Client({ name: "grimoire-independent-client-smoke", version: "1.0.0" });
  client.onerror = () => {}; // Unexpected failures are asserted without dumping credentials.
  transport = new StreamableHTTPClientTransport(new URL(endpoint), {
    requestInit: { headers: { Authorization: `Bearer ${token}` } },
    fetch: async (url, init) => {
      const method = typeof init?.body === "string" ? JSON.parse(init.body).method : init?.method;
      const response = await fetch(url, init);
      trace.push({ method, status: response.status, protocol: new Headers(init?.headers).get("MCP-Protocol-Version") });
      return response;
    }
  });
  await client.connect(transport);
}
async function tool(name, args = {}, error = false) {
  called.add(name);
  const result = await client.callTool({ name, arguments: args });
  assert.equal(result.isError, error);
  return result.structuredContent?.value;
}
try {
  const connection = await ready;
  assert.ok(connection.token && connection.endpoint);
  step = "official client initialization and negotiation";
  await connect(connection.endpoint, connection.token);
  assert.equal(client.getServerVersion().name, "grimoire-exodus");
  assert.ok(client.getServerCapabilities().tools);
  assert.ok(transport.sessionId);
  await client.ping();
  const catalog = await client.listTools();
  assert.equal(catalog.tools.length, 30);
  assert.ok(trace.some(t => t.method === "notifications/initialized" && t.status === 202));
  assert.ok(trace.some(t => t.method === "tools/list" && t.protocol === "2025-06-18"));
  console.log("PASS: official MCP TypeScript client 1.32.3 negotiated, initialized, pinged and discovered 30 tools.");

  step = "read-only permission and SDK state";
  assert.equal((await tool("game_state")).Engine, "Simulated");
  assert.equal((await tool("bot_state")).IsRunning, false);
  await tool("options_set", { option: "FastWalk", enabled: true }, true);
  assert.equal((await command("state")).speed, 8);
  await command("enable");
  await tool("options_set", { option: "FastWalk", enabled: true });
  assert.equal(await tool("options_get", { option: "FastWalk" }), true);
  assert.equal((await command("state")).speed, 30);
  await tool("options_set", { option: "UntargetSelf", enabled: true });
  assert.equal((await command("state")).untarget, true);
  await tool("options_walk_speed", { speed: 42 });
  assert.equal(await tool("options_get_walk_speed"), 42);

  step = "travel, combat and item calls through the SDK";
  await tool("map_join", { map: "battleon-1234", cell: "Enter", pad: "Spawn" });
  await tool("map_jump", { cell: "Training", pad: "Spawn" });
  await tool("map_walk", { x: 100, y: 200 });
  assert.equal((await tool("map_location")).Cell, "Training");
  assert.equal((await command("state")).location.Cell, "Training");
  assert.equal((await tool("combat_state")).IsAlive, true);
  await tool("combat_kill", { monster: "Training Golem", timeoutSeconds: 2 });
  await tool("combat_skill", { index: 1 });
  await tool("combat_cancel_target"); await tool("combat_rest");
  await tool("items_equip", { name: "Training Sword" });
  assert.equal((await tool("items_inventory"))[0].IsEquipped, true);
  assert.deepEqual(await tool("items_temporary"), []);
  await tool("items_pickup", { name: "Synthetic Drop" });
  await tool("items_map_item", { id: 1 });

  step = "bank state changes and bot lifecycle";
  await tool("bank_load"); await tool("bank_show");
  assert.equal((await tool("bank_items"))[0].Name, "Training Cape");
  await tool("bank_swap", { inventoryItem: "Training Sword", bankItem: "Training Cape" });
  await tool("bank_deposit", { name: "Training Cape" });
  await tool("bank_withdraw", { name: "Training Sword" });
  const state = await command("state");
  assert.ok(state.inventory.some(i => i.Name === "Training Sword"));
  assert.ok(state.bank.some(i => i.Name === "Training Cape"));
  await tool("bot_start");
  assert.equal((await command("state")).running, true);
  await tool("map_walk", { x: 100, y: 200 }, true);
  await tool("bot_pause"); await tool("bot_resume"); await tool("bot_stop");
  assert.equal((await command("state")).running, false);
  assert.equal(called.size, 30);
  console.log("PASS: all 30 tools invoked through the actual client; permission checks and SDK state mutations verified independently.");

  step = "invalid arguments and tool errors";
  await assert.rejects(client.callTool({ name: "options_set", arguments: { option: "FastWalk", enabled: "true" } }));
  await assert.rejects(client.callTool({ name: "unknown_tool", arguments: {} }));
  await tool("options_walk_speed", { speed: 101 }, true);

  step = "client AbortSignal cancellation";
  const abort = new AbortController();
  const cancelledCall = client.callTool({ name: "combat_kill", arguments: { monster: "McpCancellationProbe", timeoutSeconds: 60 } }, undefined,
    { signal: abort.signal }).then(() => "resolved", () => "rejected");
  await waitState(s => s.started === 1);
  abort.abort();
  assert.equal(await cancelledCall, "rejected");
  await waitState(s => s.cancelled === 1);
  assert.ok(trace.some(t => t.method === "notifications/cancelled" && t.status === 202));

  step = "native permission revocation of a pending call";
  const revokedCall = client.callTool({ name: "combat_kill", arguments: { monster: "McpCancellationProbe", timeoutSeconds: 60 } });
  await waitState(s => s.started === 2);
  await command("disable");
  assert.equal((await revokedCall).isError, true);
  await waitState(s => s.cancelled === 2);
  await tool("options_set", { option: "FastWalk", enabled: false }, true);
  console.log("PASS: real client cancellation and native permission revocation cancel in-flight SDK operations.");

  step = "session termination and reconnect";
  await command("enable");
  const terminatedCall = client.callTool({ name: "combat_kill", arguments: { monster: "McpCancellationProbe", timeoutSeconds: 60 } });
  await waitState(s => s.started === 3);
  step = "session DELETE during an in-flight SDK operation";
  await transport.terminateSession();
  step = "cancelled tool response after session DELETE";
  assert.equal((await terminatedCall).isError, true);
  step = "SDK cancellation after session DELETE";
  await waitState(s => s.cancelled === 3);
  await client.close();
  assert.ok(trace.some(t => t.method === "DELETE" && t.status === 204));
  step = "fresh session after DELETE";
  await connect(connection.endpoint, connection.token);
  await client.listTools();

  step = "token rotation and reconnection";
  await client.close();
  const restarted = await command("restart");
  assert.notEqual(restarted.token, connection.token);
  await assert.rejects(connect(connection.endpoint, connection.token));
  await client.close();
  await connect(connection.endpoint, restarted.token);
  await client.listTools();

  step = "official plugin window shutdown";
  await command("close");
  await assert.rejects(client.ping({ timeout: 3000 }));
  await client.close();
  console.log("PASS: session deletion, reconnect, token rotation, old-token rejection and plugin shutdown.");
  await command("stop");
  assert.equal(await exited, 0);
} catch (error) {
  // Step labels are deliberately fixed strings; arbitrary SDK/HTTP exception
  // text can include connection data and is not printed by this test runner.
  console.error(`FAIL: ${step}`);
  console.error(`Failure category: ${error?.constructor?.name ?? "Error"}`);
  process.exitCode = 1;
} finally {
  clearTimeout(timeout);
  if (client) await client.close().catch(() => {});
  host.stdin.end();
  const graceful = await Promise.race([exited.then(() => true), new Promise(resolve => setTimeout(() => resolve(false), 5000))]);
  if (!graceful) host.kill(); // Only the test-owned child process.
  lines.close();
}
