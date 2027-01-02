# Ruffle and legacy GBot fixes — 2026-12-31

Bot startup now carries enabled GBot performance options into the owning client
before bank and quest initialization. Bound-document loading suppresses checkbox
events, so relying on those events previously lost Hide Players, Disable
Animations and other requested options. Existing manually enabled session
options remain enabled. No GBot property names, assembly identity, safe binder
rules or command ordering change.

Ruffle cell-movement callbacks retain reload intent for the existing settings
worker instead of synchronously scanning every avatar inline. The worker merges
pending reload generations and reapplies hiding after map loading. Flash keeps
its synchronous hide callback. Visibility can briefly reconcile on the next
settings turn; game traffic is still delivered in order without dropping moves.

The Provoke command updates its owning session and configuration, then posts
control refreshes to the UI thread only while that session remains selected.
Quest discovery accepts both legacy Quest
models and literal IDs, defers unresolved variables until command execution,
and tolerates empty fields used by list-clear commands. Quest initialization
skips definitions already loaded and observes run cancellation between batches.
Historical statement types retain their serialized names and fields, with
separate implementations where the legacy conditions differ from newer commands.
The safe binder remains unchanged.

| Serialized command | Preserved behavior |
| --- | --- |
| `CmdMonstersLessThan` | Counts the live visible-monster collection; equality skips the next command. |
| `CmdPlayerAuraLessThan`, `CmdTargetAuraLessThan` | Missing aura means zero; a matching aura without a positive numeric value means one; positive fractional values round upward. Equality skips. |
| `CmdTargetAuraGreaterThan` | Uses the same legacy aura value rules with a strict greater-than condition. |
| `CmdTargetHealthLessThan` | Uses absolute HP of the current target, including equality. `Value2` controls the no-target result; `false` skips, and is the default for omitted fields. |
| `CmdVarEqualVar` | Compares expanded values case-sensitively, including string/integer variables, up to five expansion passes, and numeric expressions. |

The monster-count contract is recorded in the
[original source](https://github.com/wispie/Grimoire/blob/c2e226af94c9b5b234defb14978d2bf382d2522a/Grimoire.Botting.Commands.Misc.Statements/CmdMonstersLessThan.cs).
The legacy [target-health condition](https://github.com/zsxbb/grimcodex-ruffle/blob/a7c73d75af017c7611473ce16636fd1bde309636/grim/Grimoire/Botting/Commands/Misc/Statements/CmdTargetHealthLessThan.cs)
and [variable comparison](https://github.com/zsxbb/grimcodex-ruffle/blob/a7c73d75af017c7611473ce16636fd1bde309636/grim/Grimoire/Botting/Commands/Misc/Statements/CmdVarEqualVar.cs)
provide behavioral references. Newer forks can use different comparison rules;
they must not silently replace these legacy contracts.

Aura arrays and target HP use the existing synchronous `getGameObject` callback
with typed JSON decoding. No new callback or shipped ActionScript change is
required. Variable expansion and arithmetic have bounded size, depth and work;
invalid arithmetic remains text. `Bot.Value` and other commands are unaffected.

The editor accepts serialized numeric settings outside its initial control
ranges, including zero defaults for omitted settings. It displays the stored
values without clamping them. This prevents a valid minimal GBot from failing
in the GUI after passing deserialization. Existing walk-speed and drop-delay
fallbacks remain in place. `tests/fixtures/legacy-statement-commands.gbot` is a
synthetic file for this full loading path; it contains no user bot material.

The live Ruffle smoke check loaded this fixture through the GUI, started it,
observed command progression, and stopped it cleanly. It used the current dark
theme window. Complete farming runs and a separate light-theme/default-size GUI
retest were not performed. The compiled synthetic bridge checks exercise both
Flash and Ruffle without account data.

The compatibility smoke test also checks quest discovery and accepts optional
`-BotFile` selections to isolate reported fixtures without copying them. Tests
must continue to use `app/Bot` by default. External fixtures require explicit
authorization and must not be committed or identified in reports.

Validation entry points:

```powershell
.\exodus.ps1 build -Configuration Debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot
.\tests\Test-BotReliability.ps1 -Configuration Debug
.\tests\Test-LegacyStatementCommands.ps1 -Configuration Debug
.\tests\Test-HotStateBridge.ps1 -Configuration Debug
.\tests\Test-HotStatePolling.ps1 -Configuration Debug
.\tests\Test-RuffleBridgeResponsiveness.ps1 -Configuration Debug
.\tests\Test-RuffleNotificationBatching.ps1 -Configuration Debug
.\tests\Test-ModernRuffleUiResponsiveness.ps1 -Configuration Debug
.\tests\Test-RuffleCompactRendering.ps1 -Configuration Debug
.\tests\Test-FlashActivation.ps1 -Configuration Debug
node --test desktop-ui/tests/ruffleDiagnostics.test.mjs desktop-ui/tests/ruffleNotifications.test.mjs
git diff --check
graphify update .
```

Release validation also builds `exodus.ps1 installer`, builds Release, and runs
the repository GBot test plus `Test-UpdateService.ps1`,
`Test-StartupDiagnostics.ps1`, `Test-UpdaterMerge.ps1`, and
`Test-FlashActivation.ps1` with `-Configuration Release`. Bot reliability and
compact rendering checks run against Release as well.

See [renderer diagnostics](ruffle-renderer-diagnostics.md) for the compact High/Best
surface adjustment and its GPU cost. These fixes retain the pinned Ruffle
runtime. Synthetic responsiveness, rendering and compatibility checks do not
establish authenticated room performance or successful end-to-end farming;
those still require a controlled live session.
