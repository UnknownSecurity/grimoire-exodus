# P2.2: foreground/background policy and fairness

P2.2 keeps shared-host Ruffle movies alive while inactive or behind Home, gives
background callback lanes shorter cooperative turns, and makes opt-in idle FPS
changes reversible. It does not change Flash's frame-rate policy, the legacy
GBot format, command names, bot ordering, or the synchronous bridge contract.
The checked-in runtime bootstrap SWF is unchanged.

## Shared-frame execution and input

The previous shared-shell CSS used `display:none` for inactive iframes and
`visibility:hidden` for the hidden frame stack. A two-client fixture running the
pinned Ruffle runtime reproduced stalled frames, ActionScript timers and socket
echoes with those styles. Merely configuring `backgroundExecutionMode:
"mainThread"` did not preserve progress in that fixture.

The stack and its iframe contexts now retain layout with opacity-based hiding.
Inactive frames have zero opacity and no pointer input. The hidden stack and
inactive frames are `inert`, excluded from tab navigation and marked hidden for
accessibility. Switching tabs changes classes/attributes without moving,
recreating or navigating an iframe. Home/workbench hiding also retains contexts.
Only the selected, displayed client accepts input. Foreground game content,
players and skill animation options retain their existing behavior.

The page retains `backgroundExecutionMode: "mainThread"`. There is no new Ruffle
pause call, browser suspension, simulation shutdown or network suspension.
Ruffle describes that setting as hidden-tab execution behavior; it is not a
multicore scheduling guarantee. [Ruffle configuration reference](https://ruffle.rs/js-docs/master/interfaces/Config.BaseLoadOptions.html#backgroundExecutionMode)
WebView2 suspension can suspend timers and animation work, so it is unsuitable
for assuming an active game's continuity. [Microsoft TrySuspendAsync reference](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.trysuspendasync)

Keeping a movie alive can consume more CPU than freezing it. Opacity is a host
presentation policy, not evidence that the runtime skips all rendering. The
fixture establishes continuity and fairness, not lower crowded-room frame time.
OS scheduling, minimization, browser/runtime throttling and power-saving behavior
still need real-machine measurements.

## Cooperative native callback turns

Each Ruffle bridge retains its own ordered callback queue, existing count/byte
admission limits, owning session context and deferred drain. No callbacks are
prioritized within a queue, dropped to improve performance, or moved to a worker
thread. The next turn still yields through the existing delayed UI continuation.

| Client state | Maximum callbacks per turn | Cooperative elapsed-time target |
| --- | --- | --- |
| Selected client, game workspace displayed, window visible and not minimized | 32 | 8 ms |
| Inactive client, Home/workbench, hidden window or minimized window | 8 | 2 ms |

Root updates the scheduling state on selection/workspace/visibility/size changes.
The bridge samples its budget at the start of a turn. Switching state takes
effect on the next turn; it does not reorder already admitted work. A handler is
not preemptible, so one slow handler may exceed the target. There is no strict
latency guarantee, cross-client lockstep ordering, or global CPU reservation.

The selected client gets longer contiguous callback turns; background clients
continue making progress and release the UI thread more often. Running background
bots also use short turns, while retaining their simulation/frame-rate ownership.
Other synchronous bridge and game operations retain their existing boundaries.

## Reversible frame-rate policy

Existing preferences remain opt-in: `ThrottleInactiveClients` and
`UseActiveClientFrameRate` still default off. No new automatic stage throttle is
triggered merely by Home, window hiding, focus loss or minimization.

For Ruffle, the policy saves the acknowledged pre-policy integer cap before
applying a managed cap. Leaving that policy restores the saved cap, rather than
assuming 24 FPS. A configured inactive cap never raises a lower desired rate.
An explicit custom/legacy `Set FPS` value remains the desired restoration value.
Fractional stage caps without an explicit integer preference are left alone,
because the legacy cap operation cannot restore them exactly.

Running bots and background character operations are exempt from idle stage
throttling and the active preset. If they start while a policy cap is owned, the
policy restores the desired/pre-policy cap and hands ownership back. Otherwise
their existing rate is untouched. Bot start/stop workspace refreshes now
reconsider the Ruffle policy after initialization, without waiting for a tab
change. Existing Flash handling retains its prior path.

Writes use the existing versioned `SetFrameRate` acknowledgement. Identical
acknowledged caps avoid another bridge call. Failed acknowledgements remain
retryable and are not recorded as applied. An in-flight policy write also owns
restoration: a re-entered tab change issues a newer restoration even if the old
last-applied cap appears unchanged. The session's generation guard prevents an
older result from overwriting that newer request.

## Diagnostics and measurement

Reports identify `callbackScheduling: foreground-background-v1` for Ruffle and
include the four turn limits. Additive fixed-vocabulary aggregates are:

- `ForegroundCallbackTurns` and `BackgroundCallbackTurns`: native drain starts
  using each budget; these are turns, not callback counts.
- `CallbackSchedulingYields`: turns that reached their callback/time target.

Existing per-client callback wait/handler/queue counters, UI heartbeat, stage
cadence and process CPU/memory counters remain relevant. No frame names, account
identities, packet contents or asset URLs are added. Browser process aggregates
can cover a shared environment; never sum per-client reports as if those process
samples were disjoint.

Use the same build, renderer, quality, stage cap, viewport and visible scene with
players and skill animations on. Compare these separately, with repeated A/A
controls before A/B conclusions:

1. One foreground client.
2. Multiple clients with idle throttling off.
3. The same clients with opt-in idle throttling enabled; record every effective
   cap and keep active/background bot activity consistent.
4. Background bots running at their owned caps, then tab return and independent
   stop/disposal.
5. Home/workbench, minimize/tray/restore and reconnect scenarios, followed by a
   prolonged multi-client soak.

Compare foreground p95/p99 update cadence, callback waits, UI heartbeat, full
associated browser CPU/memory and return-to-tab delay. Capture socket/packet
latency with an explicit controlled fixture. Keep initial asset loading and
P2.1 cache mode fixed. See the [capture guide](ruffle-benchmark-capture.md).
Automatic parity captures intentionally reject hidden-foreground samples; use
separate traces for Home/minimized periods. Update cadence does not measure
presented FPS, GPU work or input-to-visible latency.

## Validation scope

`Test-BootstrapReadiness.ps1` adds Ruffle policy checks for opt-in defaults,
idle/active transitions, bot ownership, legacy FPS commands, restored caps,
no-op writes, failed acknowledgement retry, fractional baselines and re-entrant
tab switches. Both existing engine readiness suites remain included.

`Test-ModernRuffleUiResponsiveness.ps1` also compiles
`tests/fixtures/RuffleBackgroundFixture.as` into the selected ignored build
output, using the hash-checked Flex/Flash Player toolchain described in
`game-client/README.md`. This is a synthetic test SWF, not the shipped bootstrap.
The real two-client fixture uses the production Ruffle page, pinned runtime,
ModernShellHost frame attachment, callback bridge, notification sender, source
frame-stack CSS and socket adapter. Test-only reflection maps each owned socket
adapter to a synthetic loopback echo endpoint; production endpoint validation is
unchanged. The surrounding trusted shell is a synthetic event harness.

The fixture checks hidden frame/timer/ordered socket-echo progress, competing
callback FIFO lanes and UI ticks, tab return, Home hiding with inert input, and
one client's continuity after disposing its peer. Frontend production-bundle
checks cover retained iframes, active/inactive input attributes and Home hiding
at 960×620 with light/dark media emulation. These are compatibility checks,
not authenticated game performance or reconnect/soak acceptance.

## Verified commands

Debug and Release builds use isolated repository output so validation does not
replace a running client's files. For the commands below, `$configuration` is
`Debug` or `Release` and `$output` is `app/obj/p22-build/$configuration`.

| Command | Result |
| --- | --- |
| `.\exodus.ps1 build -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-RuffleEngine.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass; includes readiness/policy, real shared-host background fixture, prior bridge milestones and asset tests |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass, standalone Ruffle |
| `.\tests\Test-FlashLoadProgress.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-MultiClientBotIsolation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-HotStateBridge.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass on Flash and Ruffle |
| `.\tests\Test-FlashActivation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration $configuration -OutputDirectory $output -BotDirectory .\app\Bot` | Debug and Release loading/round-trip checks pass |
| `.\tests\Test-UpdateService.ps1 -Configuration Release -OutputDirectory app/obj/p22-build/Release` | Pass |
| `.\tests\Test-StartupDiagnostics.ps1 -Configuration Release -OutputDirectory app/obj/p22-build/Release` | Pass |
| `.\tests\Test-UpdaterMerge.ps1 -Configuration Release -OutputDirectory app/obj/p22-build/Release` | Pass |
| `npm --prefix desktop-ui run build` | Typecheck and production build pass; bundle rebuilt from the current working tree |
| `npm --prefix desktop-ui test` | 25 tests pass |
| `npx playwright test tests/ui/home.spec.ts` from `desktop-ui` with `GRIMOIRE_UI_USE_BUILD=1` | 19 production-bundle tests pass; screenshots inspected at 960×620 with dark/light media emulation |
| `.\exodus.ps1 installer` | Packaging passes using the existing ICE fallback |
| `git diff --check` | Pass |

Playwright initially lacked its browser executable. Installation used
`npx playwright install chromium --only-shell` from `desktop-ui` with
`PLAYWRIGHT_BROWSERS_PATH` set to the repository's ignored `.tools/playwright`
directory, then the UI checks passed. Downloaded browser/tool files and test SWFs
are not release payload additions.

WiX ICE validation returned exit code 204. The build's existing retry with ICE
validation suppressed produced the installer; ICE validation itself was
unavailable.

The shared-host smoke's bounded cleanup warned that its isolated synthetic
browser profile was still busy; functional checks passed and no browser or
running application process was forcibly stopped. Unrelated source edits were
retained, including concurrent work in shared UI files. The frontend bundle was
regenerated from those sources. No authenticated crowded-room frame-time,
minimize/tray behavior, reconnect or prolonged soak result is claimed.
