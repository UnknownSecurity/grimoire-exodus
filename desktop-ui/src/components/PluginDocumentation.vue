<script setup lang="ts">
import { ref, watch } from "vue";
import { BookOpen, ChevronLeft, ChevronRight } from "@lucide/vue";
const expanded = ref(true), selected = ref("intro");
const content = ref<HTMLElement | null>(null);
watch(selected, () => { if (content.value) content.value.scrollTop = 0; }, { flush: "post" });
const sections = [{'id': 'intro', 'label': 'Introduction'}, {'id': 'concepts', 'label': 'Concepts'}, {'id': 'sdk', 'label': 'SDK reference'}, {'id': 'samples', 'label': 'Samples'}, {'id': 'testing', 'label': 'Testing'}, {'id': 'building', 'label': 'Build and compatibility'}, {'id': 'trust', 'label': 'Execution and trust'}];
</script>
<template>
  <article class="workbench-panel documentation" aria-label="Plugin SDK documentation">
    <header class="workbench-title"><div><span class="eyebrow">Grimoire Plugin SDK 1.2</span><h1>Build tools that work with your bots.</h1><p>Write C# in Plugin Studio, test against a simulated bot, run against a selected client, and export a reusable DLL.</p></div></header>
    <div class="docs-layout" :class="{ collapsed: !expanded }">
      <aside class="docs-sidebar">
        <header><span v-if="expanded"><BookOpen :size="14" />Documentation</span><button type="button" :aria-label="expanded ? 'Collapse documentation navigation' : 'Expand documentation navigation'" :aria-expanded="expanded" aria-controls="plugin-doc-sections" @click="expanded = !expanded"><ChevronLeft v-if="expanded" :size="16" /><ChevronRight v-else :size="16" /></button></header>
        <nav v-show="expanded" id="plugin-doc-sections" aria-label="Documentation sections"><button v-for="section in sections" :key="section.id" type="button" :aria-current="selected === section.id ? 'page' : undefined" @click="selected = section.id">{{ section.label }}</button></nav>
      </aside>
      <div ref="content" class="docs-content">
        <Transition name="docs-section" mode="out-in"><div :key="selected">
        <section v-show="selected === 'intro'" aria-label="Introduction">
    <h2>Your first plugin</h2>
    <ol><li>Open <strong>Plugins → Plugin Studio</strong>. The starter includes a working status monitor and an executable self-test.</li><li>Choose a project name and select <strong>Save draft</strong>. Drafts are stored locally in Grimoire's writable application data.</li><li>Select <strong>Compile</strong>. Compiler errors include line and column locations; click one to jump to the code.</li><li>Select <strong>Test</strong> to execute <code>TestAsync</code> using an in-memory bot. A thrown exception fails the test; cancellation is requested after 30 seconds.</li><li>Select a client and choose <strong>Run</strong>. The plugin stays bound to that client, including after switching tabs. <strong>Stop</strong> requests cancellation of the plugin; it does not automatically stop the client's GBot.</li><li>Select <strong>Export DLL</strong> to compile the current source and save a library. Install it using Plugin Manager's Browse and Load controls. DLLs installed directly in Grimoire's Plugins directory also load on the next application startup.</li></ol>
        </section>
        <section v-show="selected === 'concepts'" aria-label="Concepts">
    <h2>Entry point and lifecycle</h2>
    <pre><code>using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class StatusPlugin : PluginBase
{
    public override string Name => "Bot status";

    public override async Task RunAsync(CancellationToken token)
    {
        var bot = await Context.Bot.GetSnapshotAsync();
        Context.Log(bot.Name + ": " + bot.CommandCount + " commands");
    }
}</code></pre>
    <p>Provide exactly one public <code>[PluginEntry]</code> class with a public parameterless constructor. Inherit <code>PluginBase</code> or implement <code>IPlugin</code>. The host calls <code>Initialize(context)</code>, then <code>RunAsync(token)</code> or <code>TestAsync(token)</code>. Override <code>Dispose()</code> to unsubscribe events and release resources. A plugin without a self-test reports “not supported,” rather than a successful test.</p>
        </section>
        <section v-show="selected === 'sdk'" aria-label="SDK reference">
    <h2>Available APIs</h2>
    <table><thead><tr><th>API</th><th>Behavior</th></tr></thead><tbody>
      <tr><td><code>Context.ApiVersion</code></td><td>SDK contract version, currently 1.2. Original plugin interfaces and assembly identity are preserved.</td></tr>
      <tr><td><code>Context.SessionId</code></td><td>Captured client identity; null in self-test mode.</td></tr>
      <tr><td><code>Context.IsTestMode</code></td><td>Distinguishes the simulated bot from a live client.</td></tr>
      <tr><td><code>Context.Bot.GetSnapshotAsync()</code></td><td>Bot name, running state, command index/count, login state and session ID. It returns data rather than mutable game objects.</td></tr>
      <tr><td><code>Context.Bot.LoadAsync(path)</code></td><td>Load a GBot without starting it. Live loading requires a stopped bot and uses the existing safe serializer.</td></tr>
      <tr><td><code>Context.Bot.StartAsync()</code> / <code>StopAsync()</code></td><td>Request a bot lifecycle operation for the captured client. Start requires a logged-in client and a non-empty bot.</td></tr>
      <tr><td><code>Context.Bot.PauseAsync()</code> / <code>ResumeAsync()</code></td><td>Use the existing bot engine's pause/resume behavior. Lifecycle requests can complete before the underlying transition finishes; read snapshots for state.</td></tr>
      <tr><td><code>Context.Log(message)</code></td><td>Write bounded editor output; installed plugins write to the native script log.</td></tr>
      <tr><td><code>Context.DelayAsync(ms, token)</code></td><td>Wait without blocking the UI and observe cancellation.</td></tr>
      <tr><td><code>Context.DataDirectory</code></td><td>Plugin-specific writable path. Create it with <code>Directory.CreateDirectory</code> before storing data. Never store mutable state beside Grimoire's executable.</td></tr>
      <tr><td><code>Context.GetServices()</code></td><td>Optional 1.1 services: Game, Storage and LifetimeToken. Throws NotSupportedException on an older host.</td></tr>
      <tr><td><code>Context.GetAutomation()</code></td><td>Optional 1.2 capabilities: Maps, Combat, Items, Bank, Options, BotControl and Ui. Throws NotSupportedException on an older host.</td></tr>
      <tr><td><code>Maps.JoinAsync(map, cell, pad, token)</code></td><td>Travel to a map, optionally with a numeric room suffix. JumpAsync moves to a cell/pad; WalkAsync takes coordinates from 0 to 10000.</td></tr>
      <tr><td><code>Combat.KillAsync(monster, seconds, token)</code></td><td>Target one monster and use skills 1–4, bounded to 1–600 seconds. Also exposes state, single skills, target cancellation and rest.</td></tr>
      <tr><td><code>Items</code> / <code>Bank</code></td><td>Detached inventory, temporary and bank summaries; equip, pickup and map items; load/show bank, deposit, withdraw and swap. Load the bank and leave combat before transferring.</td></tr>
      <tr><td><code>Options.SetAsync(option, enabled, token)</code></td><td>FastWalk, UntargetSelf, InfiniteRange, HidePlayers, DisableAnimations, LagKiller, SkipCutscenes, EnemyMagnet and AntiAfk. Custom walk speed is 1–100; FastWalk uses 30 or normal 8.</td></tr>
      <tr><td><code>Ui.ShowAsync(title, factory, token)</code></td><td>Create WinForms controls on the UI thread with PluginUi helpers. Await window.Closed; use UpdateAsync for background updates. Windows close with plugin lifetime.</td></tr>
      <tr><td><code>Context.GetServices().Game.GetSnapshotAsync(token)</code></td><td>Cached readiness, login, engine, ping and map ID without a bridge call or account identity. Cached state may lag the game.</td></tr>
      <tr><td><code>Context.WaitForBotAsync(predicate, timeout, token)</code><br /><code>Context.WaitForGameAsync(predicate, timeout, token)</code></td><td>Wait for a matching snapshot with cancellation and a finite timeout. Poll every 250 ms by default; custom intervals must be 100–60,000 ms.</td></tr>
      <tr><td><code>Context.ObserveBotAsync(observer, pollMilliseconds, token)</code></td><td>Sequential samples and asynchronous callbacks, without subscriptions or an output queue. Callbacks must honor cancellation.</td></tr>
      <tr><td><code>Context.GetServices().Storage</code></td><td>ReadTextAsync, WriteTextAsync and DeleteAsync use leaf keys and cancellation tokens. Atomic UTF-8 text writes are bounded to 64 KiB per file. Missing reads return null. Self-tests use memory storage.</td></tr>
    </tbody></table>
        </section>
        <section v-show="selected === 'samples'" aria-label="Samples">
    <h2>Wait for a logged-in client</h2>
    <p>Paste this method into the starter's entry class, replacing its <code>RunAsync</code>. Keep <code>using Grimoire.PluginSdk;</code>, <code>using System.Threading;</code> and <code>using System.Threading.Tasks;</code>. Select a client and choose <strong>Run</strong>. This example reports readiness; it makes no bot lifecycle requests.</p>
    <pre><code>public override async Task RunAsync(CancellationToken token)
{
    try
    {
        var game = await Context.WaitForGameAsync(
            state => state.IsReady &amp;&amp; state.IsLoggedIn,
            System.TimeSpan.FromSeconds(30), token);
        Context.Log("Client ready on " + game.Engine);
    }
    catch (System.TimeoutException)
    {
        Context.Log("Log in to the selected client, then run again.");
    }
}</code></pre>
    <h2>Remember a plugin preference</h2>
    <p>Use plugin storage for small settings. The key is a filename within this plugin's own directory. On the first run this example saves a default interval; later runs read the saved value. In Test mode it uses temporary in-memory storage.</p>
    <pre><code>public override async Task RunAsync(CancellationToken token)
{
    var storage = Context.GetServices().Storage;
    var value = await storage.ReadTextAsync("interval.txt", token);
    int seconds;
    if (!int.TryParse(value, out seconds) || seconds &lt; 1 || seconds > 60)
        seconds = 5;
    await storage.WriteTextAsync("interval.txt", seconds.ToString(), token);
    Context.Log("Saved interval: " + seconds + " seconds");
}</code></pre>
    <h2>Observe a bot until stopped</h2>
    <p>This method samples the selected client's bot once per second. It logs only when the command changes. Choose <strong>Stop</strong> to cancel observation; the bot keeps its own lifecycle.</p>
    <pre><code>public override async Task RunAsync(CancellationToken token)
{
    int previous = -1;
    await Context.ObserveBotAsync((bot, cancellation) =>
    {
        cancellation.ThrowIfCancellationRequested();
        if (bot.CommandIndex != previous)
        {
            previous = bot.CommandIndex;
            Context.Log("Command " + bot.CommandIndex + " of " + bot.CommandCount);
        }
        return Task.CompletedTask;
    }, 1000, token);
}</code></pre>
    <h2>Bot Run Monitor</h2>
    <p>Open <strong>Plugin Manager</strong> from the sidebar or footer plug icon to load <strong>Control Center</strong> and <strong>Official MCP</strong>. Choose a client in the drawer, then select Load beside the plugin. Control Center provides native UI for options, travel, combat and bank loading. MCP exposes 30 SDK tools to compatible local AI clients. Load MCP, choose Start server, copy its bearer token and configure the displayed URL with that token in your MCP client. Game and bot control require enabling the native checkbox. Stop server or close the window to revoke access. Studio's project menu contains the Bot Run Monitor sample; official plugins are managed in the drawer.</p>
    <p>Gameplay mutations require an idle GBot and retain the captured client, bounded deadlines and cancellation. They do not edit the bot document. Options can change while a bot runs. Bank movement and equip wait for observed state; pickup, map-item, rest, skill and walk calls acknowledge dispatch. Test mode cannot qualify live gameplay or native UI. Full API and MCP connection details are in <code>docs/sdk-1.2.md</code> and <code>docs/official-mcp.md</code>.</p>
    <p>Open <strong>Project files and exports → Bot Run Monitor example</strong> in Studio. Save your draft before switching examples. Test verifies transitions, suspected stalls and summary storage. Run observes the selected client, reports login and bot state changes, and saves a small count summary in <code>last-session.txt</code>. It never changes the bot's state. Unchanged command positions can be normal for long-running commands; stall alerts ask for review.</p>
    <p>The stall threshold defaults to 120 seconds. Set <code>stall-seconds.txt</code> through plugin storage to an integer from 10 to 3600 to customize it. Summary checkpoints occur every 30 seconds and at running/idle/stall alerts; cancellation logs the final counts. Export DLL makes the example reusable through Plugin Manager.</p>
        </section>
        <section v-show="selected === 'testing'" aria-label="Testing">
    <h2>Testing</h2>
    <pre><code>public override async Task TestAsync(CancellationToken token)
{
    if (!Context.IsTestMode) throw new System.Exception("Expected test mode");
    await Context.Bot.StartAsync();
    if (!(await Context.Bot.GetSnapshotAsync()).IsRunning)
        throw new System.Exception("Start did not update the simulated bot");
    await Context.Bot.StopAsync();
}</code></pre>
    <p>The simulated service supports load/start/stop/pause/resume without accessing game accounts or executing GBots. Tests check your code's assertions; they do not prove live-game compatibility. Test mode is <strong>not a security sandbox</strong>: ordinary C# file, network, and legacy APIs remain available to your code.</p>
        </section>
        <section v-show="selected === 'building'" aria-label="Build and compatibility">
    <h2>Compile outside Grimoire</h2>
    <p>Choose <strong>Export SDK</strong> in Plugin Studio. Create a .NET Framework 4.8 class library, reference <code>Grimoire.PluginSdk.dll</code>, and add your entry class. Use Any CPU or x86; native dependencies must support Grimoire's 32-bit process. The SDK is included with Grimoire, so avoid shipping a second incompatible SDK beside a plugin.</p>
    <p>The in-app editor supports C# 7.3, syntax highlighting, SDK completion suggestions, undo/redo, search, and live Roslyn compiler diagnostics. Plugin guidance also flags async void methods and blocking waits; these are advisory warnings, not a complete correctness or security review. It is not a full Visual Studio debugger or NuGet package manager. <kbd>Ctrl+Enter</kbd> compiles, <kbd>Ctrl+S</kbd> saves, <kbd>F5</kbd> runs, and <kbd>Shift+F5</kbd> stops.</p>
    <h2>Existing plugins and GBots</h2>
    <p>The original <code>IGrimoirePlugin</code>, <code>[GrimoirePluginEntry]</code>, and public Grimoire APIs remain available. Existing DLL plugins continue through Plugin Manager. In-app source compilation also references the main client assembly for advanced use; legacy UI access must be marshalled to the UI thread. Prefer the SDK's asynchronous bot service for session-safe work.</p>
    <p>Plugin-defined command types are not added to the GBot serializer allowlist. Existing command names, values, ordering, defaults, and the internal <code>Grimoire</code> assembly identity remain unchanged. Store plugin settings outside GBot files.</p>
        </section>
        <section v-show="selected === 'trust'" aria-label="Execution and trust">
    <h2>Execution and cleanup</h2>
    <p>Plugins execute with Grimoire's process permissions. Only run code you trust. SDK runs execute on worker threads; bot service operations marshal to the UI thread and retain their client. Cancellation is cooperative: observe the token in every loop and delay. Closing that client cancels its editor run. A plugin that ignores cancellation can require an application restart.</p>
    <p>Plugin Studio disposes a plugin when its run/test finishes. Installed plugins remain registered until explicitly unloaded. .NET Framework retains loaded assemblies even after cleanup; restart before replacing DLLs. Editor runs are limited to 30 assembly loads per application lifetime to bound development churn.</p>
        </section>
        </div></Transition>
      </div>
    </div>
  </article>
</template>
<style scoped>
.documentation { display:flex; flex-direction:column; overflow:hidden; }
.documentation > .workbench-title { flex:0 0 auto; }
.docs-layout { display:grid; grid-template-columns:180px minmax(0,1fr); flex:1; min-height:0; gap:18px; transition:grid-template-columns 180ms ease; }
.docs-layout.collapsed { grid-template-columns:34px minmax(0,1fr); }
.docs-sidebar { border-right:1px solid var(--border); padding-right:10px; overflow:auto; }
.docs-sidebar header, .docs-sidebar header span { display:flex; align-items:center; gap:6px; font-size:11px; color:var(--muted); }
.docs-sidebar header { justify-content:space-between; margin-bottom:10px; }
.docs-sidebar header button { padding:4px; }
.docs-sidebar nav { display:grid; gap:4px; }
.docs-sidebar nav button { padding:9px 8px; text-align:left; font-size:11px; white-space:normal; }
.docs-sidebar nav button[aria-current=page] { border-color:var(--accent); background:var(--surface-2); color:var(--accent-strong); }
.docs-content { min-width:0; overflow:auto; padding-right:6px; }
.docs-content h2:first-child { margin-top:0; }
.docs-content pre { max-width:100%; overflow:auto; }
.docs-content td { overflow-wrap:anywhere; }
.docs-section-enter-active, .docs-section-leave-active { transition:opacity 120ms ease, transform 120ms ease; }
.docs-section-enter-from { opacity:0; transform:translateY(6px); }
.docs-section-leave-to { opacity:0; transform:translateY(-4px); }
@media(prefers-reduced-motion:reduce) { .docs-layout, .docs-section-enter-active, .docs-section-leave-active { transition:none; } .docs-section-enter-from, .docs-section-leave-to { transform:none; } }
@media(max-width:700px) { .docs-layout { grid-template-columns:140px minmax(0,1fr); gap:10px; } }
</style>
