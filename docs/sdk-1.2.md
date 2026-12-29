# Plugin SDK 1.2 for Grimoire Exodus 1.10.0

SDK 1.2 adds gameplay automation and native plugin UI. `IPluginContext`,
`IBotService`, `IPluginServices`, the legacy DLL plugin interfaces, and SDK assembly
identity `1.0.0.0` are unchanged. The SDK file version is `1.2.0.0` and the Windows
host reports `ApiVersion == "1.2"`. This is local prerelease implementation; no
release assets have been published by this change.

Call `Context.GetAutomation()` to obtain `IPluginAutomationServices`. On a host
without this optional capability it throws `NotSupportedException`. Existing
`GetServices()` continues to supply cached game state, storage and lifetime
cancellation. Native UI services require Windows .NET Framework 4.8. This update
does not add these capabilities to other platform hosts.

| Service | Methods |
| --- | --- |
| `Maps` | `GetLocationAsync`, `JoinAsync(map, cell, pad, token)`, `JumpAsync`, `WalkAsync` |
| `Combat` | `GetStateAsync`, `KillAsync(monster, timeoutSeconds, token)`, `UseSkillAsync`, `CancelTargetAsync`, `RestAsync` |
| `Items` | `GetInventoryAsync`, `GetTemporaryAsync`, `EquipAsync`, `PickupAsync`, `GetMapItemAsync` |
| `Bank` | `LoadAsync`, `ShowAsync`, `GetItemsAsync`, `DepositAsync`, `WithdrawAsync`, `SwapAsync` |
| `Options` | `GetAsync`, `SetAsync`, `GetWalkSpeedAsync`, `SetWalkSpeedAsync` |
| `BotControl` | Cancellable `StartAsync`, `StopAsync`, `PauseAsync`, `ResumeAsync` |
| `Ui` | `ShowAsync(title, createContent, token)` returns an `IPluginWindow` with `Closed`, `UpdateAsync` and `CloseAsync` |

Each method accepts a cancellation token. Game actions run on the UI thread with
the plugin's captured client context, even after the active tab changes. Gameplay
mutations share a per-client gate and reject a running or draining GBot before each game step.
Options can be changed while a bot runs. Neither API edits the bot document or its
configuration. A bot can later apply its own configured options through its normal
lifecycle. Snapshots are detached copies; cached `Game` observations remain bridge-free,
while gameplay snapshots explicitly read the live bridge.

Travel accepts map names with an optional numeric room suffix, cell/pad strings
up to 128 characters, and walk coordinates from 0 to 10000. Most game actions have
a 30 second deadline, including time queued behind other plugin actions. They fail
on disconnect, closed client, cancellation, or a bot starting during an action.
`KillAsync` uses skills 1–4 against one selected target, with a caller-supplied
1–600 second deadline. It requires acquiring a target before observing its release;
it cancels auto-attack and the target during cleanup when no GBot owns the client.
Queued combat cleanup has a two second deadline and is abandoned if the UI cannot
service it in time, preventing expired cleanup from acting later. Target release
is the game's completion signal; it is not proof of a quest reward.
Bank operations require loading the bank and leaving combat. Transfer/swap wait
for source removal and destination presence; swaps require different item names.
Jump normalizes the legacy `Wait`/`Blank` aliases to `Enter`. Skill calls retain
the existing game suppression gate and report failure when dispatch is suppressed.
Equip waits for equipped state. Pickup, map-item, skill, walk,
rest and bank-show methods acknowledge dispatch; observe game or item state to
confirm the server's result. Calls cannot undo an action already accepted by the game.

`ClientOption` includes `FastWalk`, `UntargetSelf`, `InfiniteRange`, `HidePlayers`,
`DisableAnimations`, `LagKiller`, `SkipCutscenes`, `EnemyMagnet`, and `AntiAfk`.
Fast walk sets speed 30; disabling it restores normal speed 8. Custom speeds must
be 1–100. Desired options use the existing session-owned options manager and reload
restoration. Plugin shutdown leaves selected options in their last state.

```csharp
var api = Context.GetAutomation();
await api.Options.SetAsync(ClientOption.UntargetSelf, true, token);
await api.Maps.JoinAsync("battleon", "Enter", "Spawn", token);
await api.Bank.LoadAsync(token);
var bank = await api.Bank.GetItemsAsync(token);
```

## Native UI

Reference `Grimoire.PluginSdk.dll`, `System.Windows.Forms` and `System.Drawing`.
Create controls inside `Ui.ShowAsync`'s factory. The SDK marshals this factory and
`window.UpdateAsync` callbacks to the UI thread. `PluginUi.Panel`, `Label`, `Button`
and `Toggle` are small native helpers; arbitrary WinForms controls are supported.
Windows are owned by the application, close with the plugin lifetime, and can be
closed by the user. Keep `RunAsync` alive while the window is needed. Simulated
tests do not open UI; `Ui.ShowAsync` throws `NotSupportedException` there.

```csharp
var window = await Context.GetAutomation().Ui.ShowAsync("My plugin", () =>
    PluginUi.Panel(PluginUi.Label("Ready")), token);
try { await window.Closed; }
finally { await window.CloseAsync(); }
```

Await asynchronous SDK calls in event handlers and catch failures there, as shown
in the official Control Center source. For work started on a background thread,
use `window.UpdateAsync` before touching controls. Test mode simulates gameplay,
options and inventory/bank movement in memory, and retains the existing full-trust
plugin model. It does not sandbox ordinary C# code or verify live game behavior.

## Official plugins

Open **Plugins → Plugin Manager**, or select the footer plug icon. The Modern UI
opens a drawer from the left with **Official MCP** and **Control Center**. Choose
a client in the drawer, then select **Load** beside either plugin. The plugin stays
bound to that client when tabs change. **Browse DLL** adds a custom library for
explicit loading. The Legacy UI retains its native Plugin Manager and file picker.

Sources are `examples/plugins/OfficialControlCenter.cs` and
`examples/plugins/OfficialMcp.cs`. Both consume the public SDK without referencing
the client executable. Standalone net48 projects are included:

```powershell
dotnet build .\examples\plugins\OfficialControlCenter\OfficialControlCenter.csproj -c Release
dotnet build .\examples\plugins\OfficialMcp\OfficialMcp.csproj -c Release
```

Only install each project's `Grimoire.Official.*.dll` through Plugin Manager. The
application supplies the SDK and Newtonsoft.Json; do not overwrite host libraries.
Official plugins are managed outside the Plugin Studio editor. Their source is
available in the repository for SDK development and automated self-tests.
Windows MSI and portable packages also carry ready-to-load DLLs and offline guides
in `OfficialPlugins`; load them explicitly through Plugin Manager. See
[installation](official-plugins/README.md) and [MCP setup](official-mcp.md).

No GBot command types, serialization names, safe binder settings, command ordering,
Flash callback contracts, or ActionScript runtime artifacts change in SDK 1.2.
