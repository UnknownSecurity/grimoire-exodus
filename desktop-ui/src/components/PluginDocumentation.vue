<template>
  <article class="workbench-panel documentation" aria-label="Plugin SDK documentation">
    <header class="workbench-title"><div><span class="eyebrow">Grimoire Plugin SDK 1.0</span><h1>Build tools that work with your bots.</h1><p>Write C# in Plugin Studio, test against a simulated bot, run against a selected client, and export a reusable DLL.</p></div></header>
    <h2>Your first plugin</h2>
    <ol><li>Open <strong>Plugins → Plugin Studio</strong>. The starter includes a working status monitor and an executable self-test.</li><li>Choose a project name and select <strong>Save draft</strong>. Drafts are stored locally in Grimoire's writable application data.</li><li>Select <strong>Compile</strong>. Compiler errors include line and column locations; click one to jump to the code.</li><li>Select <strong>Test</strong> to execute <code>TestAsync</code> using an in-memory bot. A thrown exception fails the test; cancellation is requested after 30 seconds.</li><li>Select a client and choose <strong>Run</strong>. The plugin stays bound to that client, including after switching tabs. <strong>Stop</strong> requests cancellation of the plugin; it does not automatically stop the client's GBot.</li><li>Select <strong>Export DLL</strong> to compile the current source and save a library. Install it using Plugin Manager's Browse and Load controls. DLLs installed directly in Grimoire's Plugins directory also load on the next application startup.</li></ol>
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
    <h2>Available APIs</h2>
    <table><thead><tr><th>API</th><th>Behavior</th></tr></thead><tbody>
      <tr><td><code>Context.ApiVersion</code></td><td>SDK contract version, currently 1.0.</td></tr>
      <tr><td><code>Context.SessionId</code></td><td>Captured client identity; null in self-test mode.</td></tr>
      <tr><td><code>Context.IsTestMode</code></td><td>Distinguishes the simulated bot from a live client.</td></tr>
      <tr><td><code>Context.Bot.GetSnapshotAsync()</code></td><td>Bot name, running state, command index/count, login state and session ID. It returns data rather than mutable game objects.</td></tr>
      <tr><td><code>Context.Bot.LoadAsync(path)</code></td><td>Load a GBot without starting it. Live loading requires a stopped bot and uses the existing safe serializer.</td></tr>
      <tr><td><code>Context.Bot.StartAsync()</code> / <code>StopAsync()</code></td><td>Request a bot lifecycle operation for the captured client. Start requires a logged-in client and a non-empty bot.</td></tr>
      <tr><td><code>Context.Bot.PauseAsync()</code> / <code>ResumeAsync()</code></td><td>Use the existing bot engine's pause/resume behavior. Lifecycle requests can complete before the underlying transition finishes; read snapshots for state.</td></tr>
      <tr><td><code>Context.Log(message)</code></td><td>Write bounded editor output; installed plugins write to the native script log.</td></tr>
      <tr><td><code>Context.DelayAsync(ms, token)</code></td><td>Wait without blocking the UI and observe cancellation.</td></tr>
      <tr><td><code>Context.DataDirectory</code></td><td>Plugin-specific writable path. Create it with <code>Directory.CreateDirectory</code> before storing data. Never store mutable state beside Grimoire's executable.</td></tr>
    </tbody></table>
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
    <h2>Compile outside Grimoire</h2>
    <p>Choose <strong>Export SDK</strong> in Plugin Studio. Create a .NET Framework 4.8 class library, reference <code>Grimoire.PluginSdk.dll</code>, and add your entry class. Use Any CPU or x86; native dependencies must support Grimoire's 32-bit process. The SDK is included with Grimoire, so avoid shipping a second incompatible SDK beside a plugin.</p>
    <p>The in-app editor supports C# 7.3, syntax highlighting, SDK completion suggestions, undo/redo, search, and live Roslyn compiler diagnostics. Plugin guidance also flags async void methods and blocking waits; these are advisory warnings, not a complete correctness or security review. It is not a full Visual Studio debugger or NuGet package manager. <kbd>Ctrl+Enter</kbd> compiles, <kbd>Ctrl+S</kbd> saves, <kbd>F5</kbd> runs, and <kbd>Shift+F5</kbd> stops.</p>
    <h2>Existing plugins and GBots</h2>
    <p>The original <code>IGrimoirePlugin</code>, <code>[GrimoirePluginEntry]</code>, and public Grimoire APIs remain available. Existing DLL plugins continue through Plugin Manager. In-app source compilation also references the main client assembly for advanced use; legacy UI access must be marshalled to the UI thread. Prefer the SDK's asynchronous bot service for session-safe work.</p>
    <p>Plugin-defined command types are not added to the GBot serializer allowlist. Existing command names, values, ordering, defaults, and the internal <code>Grimoire</code> assembly identity remain unchanged. Store plugin settings outside GBot files.</p>
    <h2>Execution and cleanup</h2>
    <p>Plugins execute with Grimoire's process permissions. Only run code you trust. SDK runs execute on worker threads; bot service operations marshal to the UI thread and retain their client. Cancellation is cooperative: observe the token in every loop and delay. Closing that client cancels its editor run. A plugin that ignores cancellation can require an application restart.</p>
    <p>Plugin Studio disposes a plugin when its run/test finishes. Installed plugins remain registered until explicitly unloaded. .NET Framework retains loaded assemblies even after cleanup; restart before replacing DLLs. Editor runs are limited to 30 assembly loads per application lifetime to bound development churn.</p>
  </article>
</template>
