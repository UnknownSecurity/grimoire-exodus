# Plugin SDK 1.2 quick reference

Grimoire Exodus 1.10.0 supplies `Grimoire.PluginSdk.dll` beside its executable.
Reference that library from a .NET Framework 4.8 class library. Use C# 7.3 and
Any CPU or x86; native dependencies must support the host's 32-bit process.
Reference `System.Windows.Forms` and `System.Drawing` for native UI helpers.

Use exactly one public, concrete `[PluginEntry]` class with a public parameterless
constructor. Inherit `PluginBase`, implement `RunAsync(CancellationToken)`, and
optionally implement `TestAsync` for Plugin Studio's simulator. Plugins execute
in-process with full trust and cooperative cancellation.

```csharp
using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class MyPlugin : PluginBase
{
    public override string Name => "My plugin";

    public override async Task RunAsync(CancellationToken token)
    {
        var api = Context.GetAutomation();
        await api.Options.SetAsync(ClientOption.UntargetSelf, true, token);
        var window = await api.Ui.ShowAsync(Name,
            () => PluginUi.Panel(PluginUi.Label("Untarget self enabled")), token);
        try { await window.Closed; }
        finally { await window.CloseAsync(); }
    }
}
```

## Capability services

`Context.GetAutomation()` discovers the optional SDK 1.2 capabilities. Older hosts
throw `NotSupportedException`. `Context.GetServices()` still supplies game
snapshots, bounded plugin storage and `LifetimeToken`.

| Service | Operations |
| --- | --- |
| `Maps` | Location/cells, join map, jump cell/pad and walk coordinates. |
| `Combat` | Health/mana/target state, bounded kill, skill, cancel target and rest. |
| `Items` | Inventory/temporary summaries, equip, pickup and map-item requests. |
| `Bank` | Load/show, read items, deposit, withdraw and swap. |
| `Options` | Read/write options and walk speed. |
| `BotControl` | Cancellable start, stop, pause and resume. |
| `Ui` | UI-thread control factory and window lifetime/update helpers. |

Client options include `FastWalk`, `UntargetSelf`, `InfiniteRange`, `HidePlayers`,
`DisableAnimations`, `LagKiller`, `SkipCutscenes`, `EnemyMagnet` and `AntiAfk`.
Fast walk selects speed 30; disabling it restores 8. Custom speed is 1–100.

All gameplay calls retain the captured client and accept cancellation tokens.
Gameplay mutations reject running or draining GBots. Most have a 30-second
deadline; `KillAsync` accepts 1–600 seconds and uses skills 1–4. Load the bank
and leave combat before moving items. Transfer and equip wait for observed
state; pickup, map-item, rest, skill and walk methods acknowledge dispatch.
Observe game state to confirm the server result. Cancellation cannot undo a
game action already accepted.

Create controls inside `Ui.ShowAsync`'s factory and use `window.UpdateAsync` for
background updates. Await `window.Closed` to keep a UI plugin alive. Windows close
with plugin cancellation. Simulated Test mode supports game/bot/option/item state
without opening native windows; it does not sandbox ordinary C# code.

Original SDK interfaces and assembly identity `1.0.0.0` are preserved; the SDK
file version is `1.2.0.0`. Legacy DLL plugin contracts and GBot serialization
remain supported. Store plugin settings through SDK storage rather than adding
custom command types to a GBot.

Plugin Studio includes the official plugin sources and simulator self-tests.
Use Compile, Test, Run and Export DLL there, or compile an external project.
Install only your plugin DLL; retain the host's SDK and dependency libraries.
