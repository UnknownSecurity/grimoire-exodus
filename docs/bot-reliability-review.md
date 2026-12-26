# Bot reliability review

Updated: 2026-12-26.

The current changes prioritize reproducible problems in existing bot behavior.
Additional features are not required to deliver this reliability pass.

## Implemented priorities

| Priority | Problem | Change |
| --- | --- | --- |
| P1 | Restart skipped the first command because execution increments the command index afterward. | Preserve the pending first-command destination until the execution loop advances it. Normalize initial/resumed indexes before a run begins. |
| P1 | Invalid relative jumps changed the engine index before destination validation; jumps could not reach index zero. | Calculate the requested next destination without mutating state, check bounds, and account for the engine's increment. Use wide arithmetic to reject overflowing offsets. |
| P1 | Shared waits retained uncancellable delays after Stop. | Capture the owning operation's cancellation token once and honor it before/after reads, during polling delays and during final delays. |
| P1 | Equip completion watched a captured inventory object that could never reflect a later snapshot. | Check the latest inventory by item ID, keep the operation tied to its original client, and cancel on run or client shutdown. Respect the equip lock and check cancellation before writing. |
| P2 | Repainting command lists retained fonts, brushes, text formats and measured regions. | Dispose owned drawing resources on every path and preserve borrowed text-format state. Reuse the existing centering cache, whose explicit reload clears it. Plain command text follows the supplied foreground color. |

These changes preserve command type names, serialized fields, the `IBotEngine`
interface and assembly identity. They add no commands, settings format migration,
game protocol changes or new bridge callbacks.

## Decisions on the remaining candidate areas

| Area | Decision | Reason |
| --- | --- | --- |
| Safe bot loading, allowed web links, bridge escaping, bounded logs | Retain current implementations. | Existing protections already cover the primary requirements. Replacing them adds compatibility risk without an established benefit. |
| Bot lifecycle, relogin, plugin discovery and client isolation | Retain current architecture and verify relevant regressions. | Exodus owns these services per run/client and already has targeted smoke tests. |
| New conditions, third operands, Wait-until and option mutation commands | Defer feature expansion. | Useful capabilities, but no established bot workflow requires them for the current fixes. They introduce editor, serialization and control-flow contracts. |
| Quantity buy/merge, repeated quest turn-in, consumable commands and cross-cell hunting | Defer feature expansion. | Each needs current-game acknowledgement, limit handling and cancellation fixtures; presence elsewhere is insufficient justification to ship it. |
| Damage/event history, favourites and recurring-quest predicates | Defer pending a concrete use case and protocol fixtures. | These require bounded session-local state and verified current-game semantics. |
| Server scanning/cache, revised ping measurement and launcher identification | Keep existing behavior. | No reproduced Exodus failure establishes a need for extra network work, a new cache or changed request identification. |
| Capture privacy, identity masking and backgrounds | Defer optional UX work. | These need separate product requirements, actual capture-tool validation and asset review. |
| Menu rearrangement, loader grouping, cosmetics and shortcut renaming | Defer optional UX work. | Retain the modern shell and established navigation. No broad visual redesign is part of this pass. |
| Removing tools or legacy bot options | Do not remove existing capabilities as part of this work. | Existing GBot fields and user workflows remain compatibility contracts. |
| Wholesale settings, source layout, theme-control or architecture replacement | Do not adopt. | Exodus already has writable-data paths, preferences, multiple sessions and engine integration. Broad replacement would create unnecessary churn. |
| New bundled plugins, an architecture switch or unrelated website/metrics services | Do not add. | These do not address the verified bot reliability problems. |

## Verification

Build in a separate output directory so the files of a running client are not
replaced:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory app/bin/ReliabilityDebug
.\tests\Test-BotReliability.ps1 -Configuration Debug -OutputDirectory app/bin/ReliabilityDebug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot -OutputDirectory app/bin/ReliabilityDebug
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Debug -OutputDirectory app/bin/ReliabilityDebug
.\tests\Test-HotStatePolling.ps1 -Configuration Debug -OutputDirectory app/bin/ReliabilityDebug
git diff --check
```

The isolated Debug build and all four smoke scripts above passed for this
change. The repository whitespace check passed as well.

The new smoke test uses synthetic clients and inventory snapshots. It covers
valid and invalid jump destinations, integer overflow, actual engine restart
sequencing, cancellation during polling/final waits and bridge reads, equipment
acknowledgement on both engine interfaces, active-client changes, borrowed drawing
format ownership and repeated rendering. It does not read a user bot directory or
construct the application's main window.

The drawing check produces 960×620 light/dark palette previews in the isolated
build directory. Those are synthetic rendering checks; full-window interactive
testing, live-game equipment requests, real ActiveX/Ruffle execution and DPI
testing remain separate validation. No running Grimoire client is launched,
stopped or changed by this work.
