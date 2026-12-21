# Plugin development

Grimoire supports two plugin contracts. Existing DLLs implementing `Grimoire.Tools.Plugins.IGrimoirePlugin` retain their `Load`/`Unload` lifecycle and `[GrimoirePluginEntry]` marker. New plugins can reference the standalone .NET Framework 4.8 library `Grimoire.PluginSdk.dll`, implement `IPlugin` or inherit `PluginBase`, and use `[PluginEntry]`.

## In-app development

In the Modern UI, open **Plugins → Plugin Studio**. The bundled Monaco editor provides C# highlighting, undo/redo, search, SDK completion suggestions and compiler diagnostics. The bundled Roslyn compiler supports C# 7.3; users do not need Visual Studio installed to compile in the app.

1. Start from the supplied status-monitor example, which includes an executable self-test.
2. Use a project name beginning with a letter and containing only letters, numbers or underscores, up to 64 characters. **Save draft** stores source in Grimoire's writable `PluginProjects` directory. **Open draft** loads that project name; a new name opens the starter. Draft source is preserved by full reset.
3. **Compile** checks the current source. Select an error or warning to jump to its line and column. Source is bounded to 48,000 characters; compiler diagnostics are capped at 100.
4. **Test** compiles and executes `TestAsync` against a simulated bot context. Tests pass only when the method completes without exceptions. The base implementation reports that no test was supplied. Test cancellation is requested after 30 seconds.
5. Choose a client and select **Run** to compile and invoke `RunAsync`. The host captures that client even if the selected tab later changes. **Stop** requests cancellation of the plugin, independently of the client's GBot.
6. **Export DLL** compiles the current source and uses a native file picker to save the library. **Export SDK** saves the public SDK library for external projects. **Open .cs** imports bounded source through a native picker.

Keyboard shortcuts: Ctrl+Enter compiles, Ctrl+S saves, F5 runs, Shift+F5 stops. The application hotkeys are suppressed while editing or capturing a Settings shortcut.

The editor does not include a full Visual Studio debugger, NuGet package manager, or semantic completion for all .NET libraries.

Live checking runs after a short typing pause and can be disabled with **Live check**. **Check code** performs the same analysis manually. Roslyn checks syntax, types and compiler warnings without emitting or loading a DLL. Additional `GP001` and `GP002` warnings flag `async void` methods and blocking task/thread waits. Diagnostics are advisory and bounded; checking cannot prove cancellation, runtime correctness or security. Select **Problems / Output** to expand details and jump to a source location. Toolbar controls show contextual keyboard hints; file import, draft opening and DLL/SDK exports are under **Project files and exports**.

## Standalone library

Build the client with `exodus.ps1`, then create a class-library workspace:

```powershell
.\exodus.ps1 build -Configuration Debug
.\exodus.ps1 plugin -Name MyPlugin
```

Alternatively, create a net48 library in your preferred IDE and reference `Grimoire.PluginSdk.dll` exported by Plugin Studio. Any CPU and x86 are appropriate; native dependencies must support the client's 32-bit process. The SDK is already supplied by Grimoire. Do not install a different SDK version into the plugin directory.

```csharp
using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class StatusPlugin : PluginBase
{
    public override string Name => "Status monitor";
    public override string Author => "Your name";

    public override async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var bot = await Context.Bot.GetSnapshotAsync();
            Context.Log(bot.Name + ": " + bot.CommandIndex);
            await Context.DelayAsync(1000, token);
        }
    }

    public override async Task TestAsync(CancellationToken token)
    {
        if (!Context.IsTestMode)
            throw new System.InvalidOperationException("Expected test mode");
        await Context.Bot.StartAsync();
        if (!(await Context.Bot.GetSnapshotAsync()).IsRunning)
            throw new System.Exception("Start failed");
        await Context.Bot.StopAsync();
    }
}
```

## API and lifecycle

Provide exactly one public, non-abstract `[PluginEntry]` class with a public parameterless constructor. The host invokes `Initialize(context)`, then `RunAsync(token)` or `TestAsync(token)`. The SDK execution methods run on worker threads. Use the asynchronous bot service for UI-thread dispatch and session ownership.

| API | Meaning |
| --- | --- |
| `Context.ApiVersion` | SDK contract version, currently `1.0`. |
| `Context.IsTestMode` | Whether bot operations use the in-memory simulator. |
| `Context.SessionId` | Captured client ID; null in test mode. |
| `Context.DataDirectory` | Plugin-specific writable location. Create it before writing; never store mutable data beside the executable. |
| `Context.Log(message)` | Bounded editor output, or native script-log output for installed plugins. |
| `Context.DelayAsync(ms, token)` | Cancellable asynchronous delay. |
| `Context.Bot.GetSnapshotAsync()` | Data snapshot of name, running state, command index/count, login state and client ID. |
| `Context.Bot.LoadAsync(path)` | Load a stopped client's GBot through `BotJson`; never starts it. Enforces the 32 MB file bound. |
| `Context.Bot.StartAsync()` / `StopAsync()` | Request existing bot lifecycle operations. Start requires a ready, logged-in client and a non-empty document. |
| `Context.Bot.PauseAsync()` / `ResumeAsync()` | Existing pause/resume behavior. Resume requires a ready, logged-in client. |

Lifecycle operations enqueue existing engine transitions; the request can return before the transition finishes. Observe snapshots for completion. Use the caller's cancellation token in loops, waits and asynchronous work. Closing the captured client cancels editor runs and installed SDK plugin tokens. Run without a selected client is rejected in Plugin Studio. At startup, installed SDK activation is deferred until the normal synchronous client-construction stages have completed.

The simulated bot implements load/start/stop/pause/resume without loading real GBots or touching a game account. `TestAsync` should contain meaningful assertions; simulated success does not establish live-game compatibility. Test mode is **not a security sandbox**: plugin code retains ordinary .NET and legacy API access.

The editor disposes the plugin after its run or test finishes. Override `Dispose` to remove events, timers, windows and other resources. Installed plugins remain registered until explicitly unloaded; if still running, Unload requests cancellation and asks the user to retry after completion. Failed legacy initialization attempts cleanup.

DLLs execute in-process with Grimoire's trust and permissions. No API permission isolation or forced termination is provided. A plugin that ignores cancellation may require restarting the application. .NET Framework retains loaded assemblies after cleanup; restart before replacing an installed DLL. Editor loading is limited to 30 run/test assemblies per application lifetime; only eight compiled builds and 100 output messages (2,000 characters each) are retained.

## Installation and legacy access

Use Plugin Manager's **Browse → Load** flow, or place the library directly in the app's existing Plugins directory for startup loading. Selecting a file in the tree now selects it without executing it. Existing discovery locations are unchanged; subdirectories are not automatically added to startup discovery.

Existing plugins and public native APIs remain available. Advanced editor code can reference the main `Grimoire` assembly and its existing public game, UI and packet APIs. These lower-level calls still need correct threading, readiness checks, explicit session scopes and cleanup. The new bot service handles those common concerns for its supported operations. A plugin that accesses the ActiveX control directly still requires Flash; Ruffle does not supply that control.

The original `[GrimoirePluginEntry]` contract remains a Plugin Manager feature; Plugin Studio's direct run/test lifecycle expects the new SDK entry point. Existing plugins remain process-global, not automatically instantiated once per client. The modern Plugins sidebar exposes Plugin Studio, Documentation and the native Plugin Manager; arbitrary legacy menu entries are not automatically converted into Vue routes.

## GBot compatibility

The new SDK does not replace or extend the GBot file format. Preserve command names, assembly identity, order, defaults and values. All SDK bot loading uses the existing safe serializer. DLL-defined `IBotCommand` types remain excluded from its allowlist; new plugin commands cannot be inserted into a reusable legacy GBot simply by implementing that interface. Store plugin-specific metadata separately.

## Development and validation

```powershell
.\tests\Test-PluginStudio.ps1 -Configuration Debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot
```

Use `-OutputDirectory` on the build and tests when a running client holds the normal output open. For manual development verification, `--modern-ui --new-instance --no-plugins` opens a separate modern instance without forwarding into the running client or starting installed plugins. These flags do not alter saved preferences.

The smoke test compiles the shipped starter, checks compiler locations and source bounds, exercises the simulated bot and cancellation, loads/unloads a legacy DLL, rejects duplicate loading, confirms external command types stay excluded from GBots, and checks settings validation. It cleans the temporary DLL after the test process exits, because loaded assemblies remain locked for that process's lifetime.

Modern Settings uses the same saved preferences and key-binding definitions as the native legacy window. General, Performance, Key Bindings, Advanced, Logs and Version appear as sidebar sections. Experimental choices and destructive actions retain native confirmations. Official release selection continues through `UpdateService` and the existing installation path.

## Implementation validation

The implementation was checked with:

- `npm test` and `npm run build` in `desktop-ui`: four bridge/navigation regressions, Vue type checking and the packaged frontend build passed.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/plugin-studio-debug-final`: passed without replacing the running Debug client's output.
- Debug smoke scripts `Test-PluginStudio`, `Test-AppPreferences`, `Test-HotkeyGestures`, `Test-ModernUiProtocol`, `Test-ClientSessionIsolation`, `Test-MultiClientBotIsolation`, and `Test-LegacyGbotCompatibility` passed against that output. GBot checks used only `app/Bot` and shared synthetic fixtures.
- `exodus.ps1 installer`: Release compilation and MSI packaging passed. `Test-PluginStudio`, `Test-UpdateService`, `Test-StartupDiagnostics`, `Test-UpdaterMerge`, `Test-FlashActivation`, and `Test-LegacyGbotCompatibility` passed against `installer/obj/build`.
- A generated external SDK consumer compiled as a net48 library. Native editor self-test, read-only client-bound Run, cooperative Stop, DLL export, documentation navigation, modern Settings sections, and official release selection were manually checked in a separate instance.
- Graphify was refreshed and validated with zero dangling edge endpoints. Generated frontend bundles are excluded from indexing; their authored Vue/TypeScript sources remain indexed.

WiX ICE validation remains unavailable on this machine; the existing CLI fallback produced the MSI with ICE validation suppressed. Existing compiler warnings remain. Manual UI checks covered the current dark layout at the default window size; minimum-width and light-theme qualification remain open. Live-account gameplay, destructive reset/credential deletion, and applying a downloaded release were not exercised. The original running client and its settings were left unchanged.
