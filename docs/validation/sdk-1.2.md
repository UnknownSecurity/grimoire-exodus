# SDK 1.2 prerelease validation

Historical SDK expansion checks. The subsequent [Plugin Manager UI update](plugin-manager-ui.md)
replaces the official editor templates with a manager drawer.

Prepared locally for Grimoire Exodus 1.10.0. No commits, tags, pushes, release
uploads or external publication were performed. Existing unrelated working-tree
changes were preserved. No running Grimoire process was modified or stopped.

## Behavior and compatibility

- Optional SDK 1.2 capabilities expose maps, combat, inventory, temporary items,
  bank actions, client options, cancellable bot controls and native WinForms UI.
  Original SDK interfaces and assembly identity remain unchanged.
- Gameplay mutations retain their captured client, use a shared per-client gate,
  bounded waits and lifetime/request cancellation. They reject running GBots and
  stopped runs that are still draining workers or doing bank cleanup. The engine
  addition is an internal read-only busy observation; lifecycle behavior is unchanged.
- Official Control Center and MCP sources compile with the SDK, without referencing
  the main application assembly. They are available in Studio and standalone
  projects, and can be exported/installed explicitly. The footer plug opens Plugins.
- MCP exposes 30 tools, defaults to read-only control, requires a per-start bearer
  token, binds loopback only, rejects browser Origin headers, bounds requests and
  sessions, supports cancellation and revokes sessions/tokens on shutdown/restart.
- No GBot models, command names, namespaces, ordering, serializer settings, safe
  binder entries, internal Grimoire assembly identity, Flash callback contracts,
  or ActionScript/SWF artifacts were changed.

## Checks

From the repository root:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-PluginSdk.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-PluginStudio.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-HotStatePolling.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-debug -BotDirectory .\app\Bot
.\exodus.ps1 installer
dotnet build .\examples\plugins\OfficialMcp\OfficialMcp.csproj -c Release
dotnet build .\examples\plugins\OfficialControlCenter\OfficialControlCenter.csproj -c Release
git diff --check
graphify update .
```

These checks pass. Installer compilation supplies the Release payload in
`installer/obj/build`. The Release-equivalent suite also passes against that output:

```powershell
.\tests\Test-PluginSdk.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-PluginStudio.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-UpdateService.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-StartupDiagnostics.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-UpdaterMerge.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-FlashActivation.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Release -OutputDirectory installer/obj/build
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Release -OutputDirectory installer/obj/build -BotDirectory .\app\Bot
```

Only repository-controlled compatibility material was used. SDK checks cover
older context implementations, detached snapshots, storage, cancellation, options,
simulated inventory/bank movement, invalid inputs, draining-bot exclusion and
both official plugin self-tests. The HTTP integration test checks initialization,
discovery, authentication, Origin rejection, request size, session deletion, token
rotation and shutdown using synthetic state. The native UI harness checks factory
and update thread affinity and lifetime closure in its own STA message loop.

In `desktop-ui`, `npm test` passes all 28 unit tests; `npm run build` passes Vue
type checking and regenerates the embedded assets. With
`GRIMOIRE_UI_USE_BUILD=1`, `npx playwright test tests/ui/plugins.spec.ts` passes
five focused tests against the packaged frontend. Checks cover the footer entry,
official example loading, monitor self-test flow, unsaved drafts and failed
example loading at 960×620 in dark/light browser color schemes. Screenshots are
under `.tools/ui-validation-artifacts`; the Studio layout was visually reviewed.

## Limits

WiX ICE validation is unavailable on this machine; the existing CLI fallback
produced the MSI with ICE validation suppressed. Existing application compiler
warnings and the frontend's existing bundle-size advisory remain. Dependency
verification and restore succeeded; standalone plugin builds completed without
warnings. The new plugins are built but not automatically installed or published.

The subsequent [SDK and independent MCP client review](sdk-1.2-mcp-review.md)
verifies the actual plugin lifecycle with the official TypeScript client and
records additional fixes and production-path bridge regressions.
Live-account travel, kills, item movement, option effects across both game engines,
individual model-provider apps and native plugin-window appearance in
the running client were not exercised. Automated UI checks use synthetic state;
native controls were verified in an isolated harness. No accounts, external bots,
vault contents, game packets or private logs were used. The MCP implementation
does not alter Windows HTTP URL reservations, so deployment still requires a
permitted loopback URL for the selected port.
