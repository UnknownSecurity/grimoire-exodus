# Skua Script Host (clean-room compatibility layer)

Grimoire Exodus can host Skua C# scripts through a clean-room compatibility layer. The
integration is additive: the legacy `.gbot` engine, the plugin SDK and the existing UI are
untouched, and no new NuGet package is introduced (the host already ships
`Newtonsoft.Json` and Roslyn 4.8 through `Grimoire.PluginRuntime`).

## Components

| Project / folder | Target | Purpose |
| --- | --- | --- |
| `app/Grimoire.SkuaCompat` | `net48`, `x86`, C# 7.3 | Clean-room `Skua.Core.*` API surface (services, models, options, polyfills, backends contract + in-memory fake). Sources are self-contained; only the BCL and `Newtonsoft.Json` are referenced. |
| `app/Grimoire.SkuaScripting` | `net48`, `x86`, C# 7.3 | Reusable Roslyn compiler (`SkuaScriptCompiler` + `IncludeResolver`, `//cs_include` graph, net48 source rewrites) and `SkuaScriptRunner` which loads the emitted assembly in memory and invokes `ScriptMain(IScriptInterface)`. Uses the host's existing Roslyn 4.8.0 dependency. |
| `app/Grimoire.SkuaIntegration/GrimoireSkuaBackend.cs` | inside `Grimoire.exe` | `GrimoireSkuaBackend : ISkuaBackend` adapter that maps the 16 sub-contracts to Grimoire's real client APIs (`Player`, `World`, `Flash`, `Proxy`, `OptionsManager`, `AccountVault`). |
| `app/Grimoire.SkuaIntegration/SkuaScriptHost.cs` | inside `Grimoire.exe` | Host-side script lifecycle: `Prepare` (metadata + options **without executing the script**), option get/set/save, `Compile`, `RunAsync`, `Stop`, log and state events. |
| `app/Grimoire.UI/SkuaScriptForm.cs` | inside `Grimoire.exe` | WinForms window opened from **Tools → Skua Script Runner**: script picker, metadata panel, generated options form, Save / Run / Stop buttons and a live log view. |
| `tests/SkuaHostSmoke.cs` + `tests/Test-SkuaHost.ps1` | smoke test | Compiles and runs a host smoke test against the built `Grimoire.exe` output. |

## Host flow

1. **Pick a script** – `SkuaScriptForm` opens a file dialog and calls `SkuaScriptHost.Prepare(path)`.
2. **Read metadata and options without running code** – `ScriptLoader.LoadFile` parses the
   leading `/* name: ... description: ... tags: ... */` block and `Option<T>` field
   initializers syntactically. Static field initializers and `ScriptMain` are not executed.
   Options are applied to `Bot.Config` (`ScriptOptionContainer`) without overwriting stored
   values; storage is a JSON file under `%LOCALAPPDATA%\Grimoire Exodus\Skua\Options`.
3. **Host options UI** – the window renders a control per option (checkbox for `bool`, text box
   otherwise), converts values and calls `Config.Save()`.
4. **Compile and run** – `SkuaScriptHost.RunAsync` compiles the script and its `//cs_include`
   graph with Roslyn in memory (`SkuaScriptRunner`), creates a fresh `ScriptInterface`
   (so `IScriptInterface.Instance` points to the current session and `ShouldExit` starts
   `false`), loads the assembly and invokes `ScriptMain(bot)` on a background task.
5. **Logs and stop** – `Bot.Log` lines are forwarded through `IScriptInterface.LogSink` to the
   window's log box (`SkuaScriptHost.LogReceived`). The **Stop** button calls
   `SkuaScriptHost.Stop()` → `bot.Stop()` → `ShouldExit = true`, which cooperative scripts
   observe in their loops/`Wait` calls.

## Backend mapping (`GrimoireSkuaBackend`)

| Sub-contract | Grimoire source |
| --- | --- |
| `Client` | `World.SendPacket` / `World.SendClientPacket`, `Proxy.Instance.SendToClient` |
| `Clock` | `DateTimeOffset.UtcNow`, `Task.Delay` |
| `Player` | `Player` state via `Flash.Call`, `WalkToPoint`, `MoveToCell`, `GoToPlayer`, `SetSpawnPoint`, `Rest`, `Logout` |
| `Map` | `Player.Map`, `Map.Area`, `World.RoomId/Cells/Players`, `Player.JoinMap`, `Player.MoveToCell`, `World.ReloadCurrentMap`, `Player.GetMapItem` |
| `Inventory` | `Player.Inventory/Bank/TempInventory/House`, `Player.Equip`, `EquipPotion`, `Flash.Call("Transfer"/"ShowBank"/"LoadBank")` |
| `Quests` | `Player.Quests` (`Accept`, `Complete`, `Get`, `QuestTree`), `Flash.Call` for daily/completed/unlocked queries |
| `Shops` | `World.CurrentShop/Shops`, `Shop.IsShopLoaded`, `Flash.Call("LoadShop"/"BuyItem"/"BuyItemById"/"SellItem")` |
| `Combat` | `Player.AttackMonster/CancelTarget/CancelAutoAttack`, `World.Monsters`, `OptionsManager.ProvokeMonsters` |
| `Drops` | `World.Drops`, `Player.AcceptDrop` |
| `Monsters` | `World.VisibleMonsters`, `World.MonstersInMap/Monsters`, `World.AvailableMonsters` |
| `Auras` | `World.PlayerAuras/EnemyAuras`, monster auras serialized as JSON `Aura[]` |
| `Factions` | `Player.Factions` |
| `Servers` | `Server.List`, `Flash.Call("ResetServers"/"Connect"/"Login")`, `Player.Logout` |
| `Accounts` | `AccountVault.GetAccounts()` → `ManagedAccount` (usernames/labels only; passwords stay in the vault) |
| `Skills` | `Player.SkillAvailable(index)` (ms remaining), `Player.UseSkill` |
| `Host` | `SkuaScriptHost` (loaded/compiled script names, restart callback) |

All Flash-backed reads are wrapped so that a missing game client yields safe defaults
(empty lists, `null` objects, `false`, `0`) instead of throwing. `IFlashUtil` in the
compatibility layer is intentionally **not** mapped to the host's Flash bridge: its 12
members throw `NotSupportedException` ("Flash/ActiveX gerektiren islem desteklenmiyor"),
which is a documented limitation of the clean-room surface, not a silent fake success.

## Limitations

- **Flash/ActiveX:** `Bot.Flash.*` members throw `NotSupportedException`. The host's own
  client code uses `Grimoire.Tools.Flash`, which is unaffected.
- **Host-owned loops:** `IScriptKill`, `IScriptHunt`, `IScriptWait` and `IScriptDrop`
  are single-shot/cooperative in the compatibility layer. The compatibility layer does not
  run a background combat/wait/drop-pickup tick loop; scripts that expect `Bot.Kill.Monster`,
  `Bot.Hunt.*`, `Bot.Wait.For*` or `Bot.Drops.Start()` to run autonomously rely on their own
  loops or on the host loop. `GrimoireSkuaBackend.Drops.Start/Stop` only flips a flag.
- **Player target/stats:** `PlayerState.Target` is `null` and `PlayerStats` is zero-filled
  because Grimoire's legacy static API exposes no stable target/stats snapshot; class rank
  is reported as `0`. Current class is derived from the equipped `Class` inventory item.
- **Server list:** `GetServersAsync` returns Grimoire's cached `Server.List` (populated by
  the client login packet handler); it does not perform its own network request.
- **Drop filtering:** the compatibility layer keeps the filter sets in `IScriptDrop` but
  the host adapter only implements explicit `Pickup(name/id)` calls; automatic pickup
  filtering is host/script responsibility.
- **Option extraction:** only primitive constant `Option<T>` initializers are recognised;
  enum/custom types and non-constant arguments are reported as unsupported and skipped.
- **`Newtonsoft.Json` version:** `Grimoire.SkuaCompat` compiles against `Newtonsoft.Json
  13.0.4` (assembly version `13.0.0.0`) while Grimoire ships `13.0.1` (same assembly
  version). `OptionContainer.Save` uses `JsonConvert.SerializeObject` so it works with
  both versions.

## Build and smoke test

Normal repository build (Visual Studio 2022 Build Tools with the .NET desktop build tools
workload, as described in the root README):

```powershell
.\exodus.ps1 build -Configuration Debug
.\tests\Test-SkuaHost.ps1
```

The smoke test compiles `tests/SkuaHostSmoke.cs` with the in-box C# compiler against the
built output (same pattern as the other `Test-*` scripts) and verifies, without a live game
client:

- headless-safe backend defaults and command calls;
- `Bot.Flash.Call` throwing the documented `NotSupportedException`;
- metadata + `Option<T>` extraction **without executing** a static field initializer
  (marker file absent), persisted option values surviving a new host session;
- in-memory Roslyn compile and `ScriptMain(bot)` execution, log sink delivery, `Bot.Stop()`
  → `ShouldExit`, a second run with a fresh `ShouldExit`, and cooperative stop of a looping
  script;
- compile-error reporting for broken scripts.
