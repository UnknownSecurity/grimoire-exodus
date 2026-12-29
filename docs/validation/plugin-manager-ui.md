# Plugin Manager and native plugin theme validation

Subsequent [native-toast and Home validation](native-toast-home.md) resolves the
native activation-test limitation below and records the current complete suite.

The Modern UI Plugin Manager opens as a Vue drawer from the left. The sidebar
and footer plug both open it. It lists Official MCP and Control Center with
direct Load/Unload controls and a client selector, plus a native trusted-DLL
picker for other plugins. Official plugins are no longer Plugin Studio project
templates, and their manager labels do not contain “example”. The Legacy UI
retains its native manager.

The host uses a bounded catalog with opaque IDs and fixed official DLL locations.
Browsing does not execute a DLL. SDK loading captures the selected client before
deferred startup; legacy DLL loading remains supported without an SDK client.
Closing the drawer restores the previous workspace and keyboard focus. Missing
bundles, closed clients, loading failures and cooperative stopping have visible
states. Late catalog polls cannot overwrite newer action results.

Native SDK windows theme labels, buttons, toggles, inputs and nested controls on
creation, activation and SDK UI updates. Both actual bundled plugin windows were
rendered and visually inspected in dark and light themes with synthetic state.
No game connection or MCP listener was opened during visual capture.

## Checks completed

- Debug build: `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/plugin-manager-debug`.
- Debug SDK, Plugin Studio, Modern UI protocol and legacy GBot compatibility smoke
  tests, using the same output and only the repository-controlled `app/Bot` directory.
- Native SDK regressions enforce text contrast of at least 4.5:1 for standard
  plugin controls in both themes, including content added after opening.
- Catalog regressions cover fixed official IDs, no filesystem paths in browser
  state, arbitrary-path rejection, client requirements, duplicate selection and
  actual legacy DLL load/unload.
- In `desktop-ui`: `npm test` (32 passed), `npm run build`, and
  `GRIMOIRE_UI_USE_BUILD=1 npx playwright test` (97 passed). Plugin cases cover
  official client selection, load/unload, native-menu entry, custom browsing and
  cancellation, failure/retry, missing DLLs, closed clients, keyboard containment,
  focus restoration, removal of official editor templates and 960×620 layouts
  under dark and light OS preferences.
- `exodus.ps1 installer` rebuilt the MSI and portable ZIP with the new frontend,
  native theme fix, bundled official DLLs, installation guides and public notes.
- All 27 compatibility scripts in the tagged-build Windows workflow passed against
  `installer/obj/build`, using Release configuration where supported:
  ModernUiProtocol, PluginStudio, HomeContent, LegacyGbotCompatibility,
  BotReliability, MultiClientBotIsolation, KillForRecovery, PingMetric,
  UpdateService, StartupDiagnostics, SupportDiagnostics, IssueReportService,
  UpdaterMerge, FlashActivation, AppPreferences, BootstrapReadiness,
  HotStatePolling, AsyncGameUi, PerformanceCapture, PerformanceCaptureComparison,
  RuffleNotificationBatching, RuffleAssets, RepositoryAuthentication, Legionnaire,
  ClientSessionIsolation, PluginSdk and RuffleRuntimeCatalog.
- `Test-BundledPlugins.ps1` passed for both actual bundled DLLs.
- `Test-OfficialMcpClient.ps1` passed with the bundled MCP DLL and official
  TypeScript MCP client 1.32.3: negotiation, all 30 tools, independent SDK state,
  permissions, cancellation, revocation, session deletion, reconnect, token
  rotation and shutdown. These two checks used `.tools/plugin-manager-debug`
  and `installer/obj/stage/OfficialPlugins` as their output/plugin locations.
- `Test-ReleasePackages.ps1` passed: MSI/ZIP byte parity, SDK identity/version,
  plugin presence, guide freshness, Community Bot provenance and metadata.
- The prerelease build manifest and versioned SHA-256 list were regenerated and
  verified after rebuilding. `git diff --check` passed and Graphify was updated.

## Limits

WiX ICE validation was unavailable; the existing fallback linked successfully
with ICE validation suppressed. Actual installation/upgrade and launch-after-setup
were not performed. Existing compiler warnings and the frontend size advisory remain.

The additional `Test-ModernToast.ps1` check timed out waiting for its synthetic
foreground-dependent popup. The notification presenter deliberately hides when
its owner is inactive. Its browser regressions passed; this native activation
check is not counted as a pass.

No running Grimoire process was modified or stopped. No live-account gameplay
was tested. Packages remain local; the separately authorized GitHub action updates
only the prerelease description and leaves its assets and release status unchanged.
