# Packet-spammer stall: root cause and validation

The intermittent client-session isolation failure is fixed in the 1.10.0
prerelease working tree. No running Grimoire process was changed or stopped.

## Root cause

The second spammer was waiting for an asynchronous continuation, with no worker
exception. Diagnostics showed no synchronization context at the iteration event,
followed by a `WindowsFormsSynchronizationContext` by the time the bridge sent
the packet. That worker had no WinForms message loop.

`Proxy.LogClientPacket` references the packet logger and packet tamperer singleton
forms behind disabled-capture flags. Their implicit static constructors allowed
`beforefieldinit` initialization: the runtime could construct the forms while
preparing the routing method, even when neither capture branch executed. Creating
the controls installed a WinForms synchronization context on the worker. The
spammer's ordinary awaits then captured that context and posted continuations to
a thread that never pumped them. The test reported this as another client's
spammer stalling after the first client was stopped; cancellation tokens were
separate and were not the cause.

## Changes

- Explicit static constructors on `PacketLogger` and `PacketTamperer` keep form
  construction at actual singleton access. Disabled capture no longer creates UI
  on a sending worker.
- Spammer sends, delays and outer worker completion use `ConfigureAwait(false)`.
  Background progress and cancellation therefore remain independent of a context
  installed during a send or event callback. Session scope still flows through
  ExecutionContext; packet routing and public plugin/GBot contracts are unchanged.
- Two deterministic regressions run in `ClientSessionIsolationSmoke`: sending
  with capture disabled must leave a clean worker context unchanged; installing
  an unpumped context during a send must not capture progress or cancellation.
- `Test-ClientSessionIsolation.ps1 -Repeat N` compiles once and runs fresh smoke
  processes, stopping at the first failure. Existing deadlines are unchanged.
- The full suite exposed a Home test pinned to version `1.9.0`. Its assertion now
  checks numeric version parsing and equality with assembly informational metadata,
  retaining the release-channel-suffix check for future versions.

## Evidence

Before the fix, diagnostic repeated runs reproduced the original stall on
iterations 13 and 8, with a pending task and no exception. The disabled-capture
regression then failed deterministically against the earlier build, reporting
unexpected WinForms context installation. With singleton initialization corrected
but ordinary awaits retained, the injected-context regression still failed. Both
pass with the complete fix.

Afterward, 30 consecutive Debug runs and 30 consecutive Release runs passed,
including both deterministic regressions and the original isolation tests. No
automatic retry or longer timeout was added.

Commands from the repository root:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory .tools/spammer-fix-debug
.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug -OutputDirectory .tools/spammer-fix-debug -Repeat 30
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -OutputDirectory .tools/spammer-fix-debug -BotDirectory .\app\Bot
.\exodus.ps1 build -Configuration Release -OutputDirectory .tools/spammer-fix-release
.\tests\Test-ClientSessionIsolation.ps1 -Configuration Release -OutputDirectory .tools/spammer-fix-release -Repeat 30
```

All Windows compatibility smoke checks listed in `.github/workflows/tagged-build.yml`
pass against the isolated Release output. This also includes the official MCP
client and native toast checks. Scripts with build-output support were invoked
with `-Configuration Release -OutputDirectory .tools/spammer-fix-release`;
standalone scripts retain their own synthetic scratch directories. The exact list:

```powershell
$checks = @(
    'ModernUiProtocol', 'PluginStudio', 'HomeContent', 'LegacyGbotCompatibility',
    'BotReliability', 'MultiClientBotIsolation', 'KillForRecovery', 'PingMetric',
    'UpdateService', 'StartupDiagnostics', 'SupportDiagnostics', 'IssueReportService',
    'UpdaterMerge', 'FlashActivation', 'AppPreferences', 'BootstrapReadiness',
    'HotStatePolling', 'AsyncGameUi', 'PerformanceCapture', 'PerformanceCaptureComparison',
    'RuffleNotificationBatching', 'RuffleAssets', 'RepositoryAuthentication',
    'Legionnaire', 'ClientSessionIsolation', 'PluginSdk', 'RuffleRuntimeCatalog',
    'OfficialMcpClient', 'ModernToast'
)
foreach ($check in $checks) {
    $script = Get-Command ".\tests\Test-$check.ps1"
    $arguments = @{}
    if ($script.Parameters.ContainsKey('Configuration')) { $arguments.Configuration = 'Release' }
    if ($script.Parameters.ContainsKey('OutputDirectory')) { $arguments.OutputDirectory = '.tools/spammer-fix-release' }
    if ($check -eq 'LegacyGbotCompatibility') { $arguments.BotDirectory = '.\app\Bot' }
    & $script @arguments
    if ($LASTEXITCODE -ne 0) { throw "Smoke check failed: $check" }
}
```

Legacy GBot compatibility passes in both configurations using only repository
controlled material. No serialized command names, ordering, defaults, binder
allowlists, assembly identities, Flash callbacks or ActionScript artifacts changed.

In `desktop-ui`, `npm test` passes 28 unit tests, `npm run build` passes type
checking and frontend packaging, and `GRIMOIRE_UI_USE_BUILD=1 npx playwright test`
passes all 85 UI tests against the packaged frontend. Existing compiler warnings
and the frontend bundle-size advisory remain. `git diff --check` passes and
Graphify is refreshed. Live-account gameplay and optional live/profiling tools
are outside this synthetic Windows release-suite validation.
