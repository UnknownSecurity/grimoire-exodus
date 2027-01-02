# Native Ruffle runtime

This is an unreleased desktop integration. Published packages are unchanged.

## Architecture and distribution

One MSI and portable ZIP contain the existing x86 application at the root and
the x64 application in `x64/`. On 64-bit Windows the entry point starts its x64
peer before constructing the UI or single-instance broker. On 32-bit Windows it
remains in the x86 application. There is no installer architecture question.
The MSI conditions the entire x64 subtree on `VersionNT64`. Optional
`build -Architecture x86|x64` switches are developer validation controls;
normal builds and installers use `Unified`.

`GameRuntimeManager` centralizes process/OS architecture, availability, and the
immutable engine selected at startup. An x86 process exposes Flash only and
ignores a saved Ruffle preference. An x64 process exposes Flash and a verified
native Ruffle installation. Engine changes require a full application restart;
new sessions cannot mix engines in the current process. Existing close and
running-bot confirmations remain in place.

Flash uses the existing pinned archive, unchanged x86 OCX pin, and a separate
x64 OCX pin. The x64 manifest is generated from the versioned x86 manifest with
an `amd64` identity. Each executable activates its matching app-local OCX without
system registration. Both managed builds retain the internal `Grimoire`
assembly identity. The global keyboard hook now uses pointer-sized native
parameters and handles while retaining its public legacy delegate type; this
fixes pointer truncation exposed by actual keyboard input in the x64 build. Architecture-specific binary plugins still require a
compatible process; the original x86 application remains available.

## Native API and ownership

The engine is built from GrimCodex Ruffle commit
`5ded8116bafc31b5a99910ac8c49619f01a913fd`, based on Ruffle
`0.8.0-nightly.2026.11.10`. Its Rust FFI implementation was inspected before
binding it. Stock Ruffle does not supply this DLL host ABI.

`native-runtime/exodus-runtime.patch` adds ABI version 2, startup, expiring
requests, and engine-state exports. Availability checks validate the DLL SHA-256, AMD64 PE
machine, ABI version, required exports, and Windows loader dependencies. The
Rust/MSVC build uses a static C runtime and restricted dependency lookup.
Initialization errors are reported without a web or Flash fallback.

Start receives the parent HWND, writable data directory, trusted SWF, base/spoof
URLs, dimensions, and rooted Cdecl callbacks. Rust copies borrowed UTF-8
arguments during the call. Its dedicated native thread owns the embedded GPU
window and event loop. A pinned Windows-only winit adjustment permits independent
engine threads and replacement sessions. Other platform guards are unchanged.

`NativeRuffleFlashBridge` implements the existing `IFlashBridge` and readiness
contracts. Bot commands retain their names, arguments, serialized result
conventions, and session context. Native results are freed through the matching
engine allocator. Synchronous `modifyServers` replies use that allocator and
transfer ownership to Rust. Borrowed callback pointers are copied immediately.
Delegates remain rooted until shutdown actually joins the engine thread, including
failed startup. The former upstream three-second best-effort shutdown is removed. The DLL stays
loaded for the process lifetime because Rust owns global allocator/GPU state.

UI notifications use an ordered queue capped at 4 MiB/4,096 entries, drained in
32-entry/6 ms slices. Overflow or a stopped native engine faults and cancels
that session. A two-second call deadline cancels requests that have not started;
they cannot mutate game state later. An executing call is never retried. A timeout
stops only its captured bot run and leaves a healthy game session able to recover.
Delayed cleanup rechecks run ownership after acquiring the transition gate.
Cancellation-aware worker reads preserve the public synchronous
GBot contract. Existing hot-state snapshots and transition-only option writes
remain available. The application waits for native cleanup before process exit. The existing explicit memory-reclamation action also requests native cache/AVM cleanup; it retains its cooldown and does not become a periodic collection loop.

Embedded release builds use Rust unwinding and a per-session engine boundary.
A renderer panic can stop its own session without deliberately aborting the CLR
host. Cleanup guards against a second worker panic during unwinding. This does
not isolate a native access violation or a failing graphics driver. The test-only
fault-injection feature is excluded from distributed packages.

## Networking, files, and browser independence

The unchanged production bootstrap receives `grimoireRuffle=1`, byte-loads AQW,
and restores its asset origin. Server-list rewriting uses the existing
session-bound proxy. Native SmartFox sockets connect directly to that TCP proxy;
there is no WebSocket tunnel or browser asset relay in this path.

Configuration, shared objects, temporary trusted movies, and bounded crash
diagnostics live below `AppPaths.DataDirectory`. Normal native trace-file logging
is disabled. The adapter leaves the CLR's Windows exception filter in place.
Temporary movies are removed after their owning runtime shuts down.

The native game adapter does not construct WebView2 or load web Ruffle. Modern
UI retains its separate browser host; native gameplay also runs through the
WinForms interface without a browser runtime. The former web bridge and pinned
web assets remain explicit diagnostics for reproducible comparisons. The
application factory selects only Flash or native Ruffle.

## Build and checks

The first native build needs network access, Git, Rust 1.96.0, and the Windows
Visual C++ toolchain. Downloaded tools, DLLs, OCXs, and test outputs are untracked.

```powershell
.\exodus.ps1 build -Configuration Debug
.\tests\Test-NativeRuffle.ps1 -Configuration Debug -FaultInjection
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -Platform x64 -OutputDirectory .\app\bin\Debug\x64 -BotDirectory .\app\Bot
.\tests\Test-FlashActivation.ps1 -Configuration Debug
.\tests\Test-FlashActivation.ps1 -Configuration Debug -Platform x64 -OutputDirectory .\app\bin\Debug\x64
```

Preserve an isolated pre-migration build before comparing implementations:

```powershell
.\tests\Test-NativeRuffle.ps1 -Configuration Debug -Measure -BaselineDirectory .\app\obj\native-baseline -SoakSeconds 600
.\tests\Test-NativeRuffle.ps1 -Configuration Release -MultiClientSeconds 180
```

The comparison uses an identical silent synthetic SWF, a visible 960×620 window,
and High quality. It records initialization, aggregate host/browser private and
working-set peaks, CPU expressed as one core, bridge-call percentiles, SWF
`ENTER_FRAME` rate, and memory growth. Phases cover idle, animated vector density,
scene replacement, recovery, and a soak. SWF frame rate is not a GPU presentation
counter. The old web package and optimized native fork have different versions;
results compare the delivered implementations rather than isolating browser
overhead alone. Synthetic density is not an authenticated crowded-room benchmark.

## Reported failures and regression coverage

Recent live reports exposed two separate failure paths. A busy engine could exceed
the bridge deadline and be incorrectly presented as a failed initialization. A
native renderer panic could abort the whole application because of the upstream
release profile. Diagnostics also exposed stale Bot Manager list selections.

The revised adapter distinguishes deadlines from stopped engines, suppresses
expired queued actions, and contains unwinding engine failures at their session
boundary. Bot Manager rechecks selection ownership and bounds on the UI thread.
The managed regressions passed captured-run cancellation and stale command-list
delivery. Native fault tests passed a 2.6-second stall, recovery, suppression of an
expired mutation, and a deliberate engine panic while another session remained
usable. The raw GPU allocation failure behind the live renderer panic still needs
longer live qualification; these tests do not establish driver-fault isolation.

The updated frontend passed 39 Node tests and 119 browser tests, including dark
and light 960×620 layouts, native availability, and save-before-restart behavior.

## Measured results and validation status

On the same machine and identical synthetic fixture, the earlier web build and
native build produced the following observations. CPU is percent of one core;
FPS is the SWF frame counter. These are single controlled runs, not universal
performance claims.

| Phase / metric | Web 0.7.1 | Native ABI 2 |
| --- | ---: | ---: |
| Initialization | 1,877 ms | 1,458 ms |
| Idle: peak private memory | 308.1 MiB | 247.1 MiB |
| Idle: peak working set | 468.9 MiB | 192.2 MiB |
| Idle: CPU | 37.8% | 35.8% |
| Idle: SWF FPS | 60.0 | 60.0 |
| Idle: bridge p95 | 32.09 ms | 0.46 ms |
| Dense vectors: peak private memory | 304.5 MiB | 256.1 MiB |
| Dense vectors: peak working set | 480.3 MiB | 201.1 MiB |
| Dense vectors: CPU | 52.5% | 44.8% |
| Dense vectors: SWF FPS | 60.0 | 60.1 |
| Dense vectors: bridge p95 | 32.14 ms | 0.53 ms |
| Scene replacement: peak private memory | 401.2 MiB | 317.6 MiB |
| Scene replacement: peak working set | 558.9 MiB | 229.8 MiB |
| Scene replacement: CPU | 51.0% | 50.3% |
| Scene replacement: SWF FPS | 59.9 | 59.9 |
| Scene replacement: bridge p95 | 32.06 ms | 0.45 ms |
| Recovery: peak private memory | 398.5 MiB | 308.6 MiB |
| Recovery: peak working set | 556.5 MiB | 219.6 MiB |
| Recovery: CPU | 47.1% | 44.9% |
| Recovery: SWF FPS | 60.0 | 60.0 |
| Recovery: bridge p95 | 32.06 ms | 0.53 ms |

The updated native build completed a 600-second soak with 1,199 synthetic scene
replacements: peak private memory 328.0 MiB, net growth
14.6 MiB, about 59.9 SWF FPS, and bridge p95
0.58 ms. This is not proof of leak-free operation. CPU and startup
vary between runs, and caches were not reset. A subsequent extended live run
exposed high memory retention, as described below; the reported memory problem
is not resolved. The [aggregate synthetic evidence](validation/native-ruffle-synthetic.json)
contains the raw numerical observations, fixture hash, native build identifiers,
and comparison limits. It contains no private gameplay or bot data.

A separate three-minute test ran six visible native engines in one process with
independent animated scenes, 360 scene replacements, explicit memory cleanup,
and joined shutdown. Every scene continued advancing and kept its own actor
state. Aggregate peak private memory was 1,102.9 MiB, with 82.1 MiB net growth.
This stresses concurrent native lifetimes; it is not six authenticated AQW
accounts or a long-term leak test.

At inspection after about eight hours, an isolated authenticated Modern UI
process remained responsive with one visible native client, but held about
4,026 MiB private memory. Explicit cleanup lowered its working set from about
1,412 to 626 MiB while private memory remained about 4,023 MiB. A subsequent
in-memory heap snapshot found only 15.7 MiB committed to the managed heap out
of about 3,947 MiB process private memory. The workload during the unattended
interval was not instrumented, so this does not establish a growth rate or a
specific allocator leak. It does establish an unresolved retention problem
outside the managed heap. Working-set trimming is not a fix for that problem.
The [sanitized live observations](validation/native-ruffle-live-observations.json)
record the measurements and limits without account, room, packet, or bot data.

Debug and Release native lifecycle checks passed real compiled SWFs, concurrent
session isolation, closing one session while another stays usable, resize,
shutdown/reinitialization, explicit native memory cleanup, cancellation,
immutable process selection, x86 native unavailability, and missing/corrupt/
wrong-bitness DLL rejection. Both architecture-compatible Flash paths and native
legacy-statement fixtures passed. The authorized external corpus passed loading
and round trips without copying private data into the repository.

The actual x64 native client authenticated, connected through the TCP proxy,
rendered a populated room and effects, accepted movement/keyboard input, and ran
and stopped the safe repository GBot fixture. Closing an unused native session
left the authenticated session working. No game chat was sent. Actual input
exposed a legacy 32-bit keyboard-hook pointer truncation bug, which was corrected
and retested. Full private farming completion, a controlled crowded combat
comparison, an actual 32-bit Windows installation, and per-machine installation
in a clean VM remain unverified.

Unified Debug and Release builds passed. The Windows smoke matrix passed all
58 included scripts; the four separately exercised entry points also passed:
native runtime, native packaging, release packaging, and legacy GBot
compatibility. Repository and authorized external compatibility checks passed
loading and round trips in Debug and Release for x86 and x64. Release-equivalent
update, startup/recovery, updater merge, and Flash activation checks passed.
The unified MSI and portable payload checks passed architecture, native digest,
ABI, production-feature, attribution, plugin, and payload parity checks.
WiX ICE validation was unavailable (exit 204); the existing validation-suppressed
link fallback produced the MSI. A clean-machine installation remains untested.

Actual GUI restart checks passed both Flash-to-saved-native and
native-to-saved-Flash transitions. The old process exited before its replacement
used the selected engine. The latest production build also authenticated and
rendered populated gameplay in Legacy and Modern UI. A repeat safe-fixture
load/run in the latest Modern UI session could not be completed because the
desktop control tool could not focus the owned file picker; the earlier live
fixture run and automated compatibility checks passed.

These checks qualify the tested behavior, not the unresolved long-session memory
retention or the underlying GPU allocation failure. Controlled crowded combat,
completed private farming runs, and extended concurrent authenticated sessions
remain necessary before claiming those reports fixed. The current prerelease
description was updated to announce Beta and state these limits. Its existing
tag and downloadable assets were preserved; no new release or binaries were
published.

## Memory and GPU follow-up — 2027-01-01

The follow-up addresses specific ownership and allocation paths found while
investigating the extended-session report:

- GPU error, device-loss, and upload accounting now belong to each device.
  One device's failure cannot set another client's error flag. The callback
  state holds no device reference, avoiding a callback ownership cycle.
- Each window owns its maintenance schedule. A process-wide timer previously
  allowed one client to consume the sweep opportunity for other clients whose
  shape registries live on separate threads.
- An arena reservation acquires its return guard before uploading. A skipped
  upload or unwinding now returns the reservation after the normal GPU reuse
  delay instead of leaving its bytes marked in use.
- Frames that upload more than 16 MiB release their retained staging belt after
  unmapping its buffers. Recorded commands retain their resources until the GPU
  finishes. Explicit cleanup also releases retained upload buffers and unused
  globals; normal frames keep the reusable belt.
- Globals-buffer creation checks the allocation error before attempting a map.
  It releases idle resources and retries once, and caches only a valid buffer.
  Persistent failure stops the affected session through the existing native
  failure boundary. A GPU-loss notification stops that session's bot and exits
  its native event loop, releasing the failed renderer without waiting for the
  user to close the faulted tab. Other devices and clients remain independent.

The final native fault suite passed 96 failed-upload reclamation checks, three
allocation-retry checks, transient deadline recovery, expired-action suppression,
one simulated device loss, and two contained engine panics. The independent
client remained usable after each failure, and the failed worker reached its
stopped state. These are deterministic injected
failures on a real GPU-backed renderer, not deliberate exhaustion of the user's
graphics memory. The synthetic probes now keep their runtime data and crash
files inside their own test directories.

A fresh live baseline ran for 1,203 sampled seconds and stayed responsive. Peak
private memory was 2,047.3 MiB; peak counted Rust allocations were approximately
600.9 MiB. Shape geometry fell from a 262.3 MiB peak to 144.9 MiB while private
memory remained 1,957.7 MiB at the end. This supports inspecting retained native
resources as well as live Rust allocations. The scene and other players were
uncontrolled, and the interval includes login; this is not a controlled gameplay
comparison or a per-hour growth estimate.

The preserved native build and final production build completed the same silent
fixture at High quality in a visible 960×620 host, including a 300-second soak
with 599 scene replacements each:

| Soak metric | Before these fixes | Final production build |
| --- | ---: | ---: |
| Peak private memory | 327.5 MiB | 327.7 MiB |
| Net private growth | 22.6 MiB | 12.5 MiB |
| CPU, percent of one core | 47.2% | 48.6% |
| SWF frame rate | 59.7 FPS | 59.8 FPS |
| Bridge p95 | 0.76 ms | 0.68 ms |

Initialization measured 1,572 ms before and 1,831 ms in the final build. Peak
memory was effectively unchanged; the smaller net growth in this run is not
proof of leak-free operation. These are single runs with other interactive
clients sharing the machine. SWF frame rate is not GPU presentation rate.
A separate candidate test passed six visible engines for 180 seconds and 360
scene replacements, peaking at 1,121.5 MiB private memory with 94.1 MiB net growth.
The [aggregate evidence](validation/native-ruffle-memory-fixes.json) preserves
the exact fixture and runtime identifiers, candidate data, and final-build data.

The repeat live test window was later observed with another client and a running
bot. Its client creation times were not instrumented; later process totals
cannot be attributed to single-client retention. That window was restarted only
after explicit user approval. The assistant sent no game chat.

A separate bounded allocator run recorded live game objects, Windows heap
commit, and GPU allocator use/reservation. Over roughly ten minutes of variable
gameplay it observed about 1,161–1,447 MiB private memory, 351–452 MiB counted
Rust allocations, and 416–544 MiB GPU reservation. The shader-pipeline count
remained 392 during those samples, and unused SWFs were being freed. These
measurements locate resource ownership; they do not establish a steady-state
limit or reproduce the original eight-hour report. Diagnostic hooks and data
collection are excluded from the production runtime and packages.

Final Debug and Release builds, native allocation/lifecycle regressions, bot
reliability and legacy statement checks, both authorized compatibility corpora
in x86/x64, update/recovery/merge checks, Flash activation, and unified MSI/ZIP
validation passed. Packaging checks also reject compiled test-hook markers.
WiX ICE validation remains unavailable; a clean-machine install remains untested.
Longer authenticated sessions remain necessary to establish whether the original
eight-hour growth has been resolved. Native access violations and graphics-driver
failures remain outside Rust panic containment.

The comparison tool accepts a preserved native build as well as a web baseline:

```powershell
.\tests\Test-NativeRuffle.ps1 -Configuration Release -OutputDirectory .\app\obj\native-memory-release\x64 -Measure -NativeBaselineDirectory .\app\obj\native-memory-baseline\x64 -SoakSeconds 300 -MultiClientSeconds 180
```

Preserve the complete baseline payload before replacing its native DLL. The
native-baseline and web-baseline options are mutually exclusive.

## Exodus native menus and branding

The native right-click menu now uses the Exodus purple accent, product header
and Beta badge, grouped playback/display controls, a full-width process-memory
card and equal-width overlay/cache actions. Its expanded controls scroll within
small windows. Menus and native prompts follow the host's light/dark selection;
the theme command is queued per native session and does not block the UI thread.
The additional theme export is optional for existing ABI 2 engines. The embedded
engine cannot offer or perform a standalone restart that bypasses the host's
running-bot confirmation.

Fresh native profiles render at 100% scale instead of the inherited 95% default,
avoiding an unnecessary downsample at small window sizes. An explicitly saved
render scale remains unchanged. This changes initial rendering load; the earlier
performance measurements identify their original DLLs and are not measurements
of this new default.

Window titles, prompts, diagnostic product labels, icons and file metadata use
Exodus branding. Existing native setting/crash-marker files are copied once to
the new names without replacing a destination or deleting an old file. Legal
copyright, licenses, corresponding-source links, upstream module names and
compatibility identifiers remain deliberately identifiable. Rebranding does not
make the imported renderer or autocomplete original Exodus work.

The pinned source contains the process-global GPU error state, retained staging
buffers and unchecked mapping path addressed by the memory/GPU follow-up. Those
are inherited implementation paths corrected by the local patch. Multi-client
hosting exposes ownership problems differently from a standalone engine.
The evidence does not identify every reported freeze as an upstream bug, and
does not establish that the original hours-long growth has been eliminated.

A read-only check of upstream HEAD
`d192b5b413b74cb754718ad32ea7bdf62068c337` also found those patterns still present:
[shared GPU error state](https://github.com/zsxbb/grimcodex-ruffle/blob/d192b5b413b74cb754718ad32ea7bdf62068c337/engine/ruffle/render/wgpu/src/lib.rs#L745),
[buffer initialization](https://github.com/zsxbb/grimcodex-ruffle/blob/d192b5b413b74cb754718ad32ea7bdf62068c337/engine/ruffle/render/wgpu/src/globals.rs#L63),
[arena failure return](https://github.com/zsxbb/grimcodex-ruffle/blob/d192b5b413b74cb754718ad32ea7bdf62068c337/engine/ruffle/render/wgpu/src/arena.rs#L242)
and [process-wide maintenance state](https://github.com/zsxbb/grimcodex-ruffle/blob/d192b5b413b74cb754718ad32ea7bdf62068c337/engine/ruffle/desktop/src/app.rs#L549).
This is source inspection, not a fresh reproduction against upstream binaries.

`Test-NativeRuntimeBranding.ps1` checks production metadata/icon identity, visible
legacy labels, test-hook exclusion and preserved third-party notices. Native
layout checks cover compact/default/large viewports and both themes; lifecycle
regressions verify theme isolation and native-setting preservation.

## Extended endurance qualification

Prerelease publication uses the completed build, compatibility, native lifecycle
and packaging checks. Extended endurance is follow-up work rather than a release
gate. The [publication validation snapshot](validation/native-ruffle-release-validation.json)
records the measured durations and explicitly identifies incomplete eight-hour
runs. Existing production counters were sampled read-only; test-only entry points
were not enabled in the production runtime.

The completed-command cleanup queue is bounded to two waiting batches. When its
worker falls behind, additional completed batches are released on the producing
thread outside the queue lock. This retains the existing inline cleanup path;
cleanup is never skipped. Saturation tests hold the worker, submit a burst, and
verify the waiting bound, immediate overflow release, exact final destruction and
lock-free destruction. A separate regression covers a disconnected worker. The
real-GPU lifecycle suite exercises both ordinary and forced inline cleanup.
This bounds a resource-retention risk under bursts; the observed low-backlog
trace does not identify it as the cause of the earlier long-session growth.

The endurance harness uses independent animated synthetic scenes, repeated
scene replacements, a ten-second per-client frame watchdog and bounded
count-only memory/CPU/latency samples. It does not request forced cache cleanup,
restart a failed client or involve accounts/game chat. A successful completion
includes joined native-worker shutdown; a partial run is not an eight-hour pass.
Memory trends still require interpretation after the run. Normal runtime
maintenance remains enabled. A gap of more than ten seconds in the synthetic
observer fails qualification rather than counting an interrupted interval.

```powershell
.\tests\Test-NativeRuntimeEndurance.ps1 -Configuration Release -Seconds 28800 -Clients 6
```

An actual production application session is observed separately with an isolated
writable profile and aggregate health/memory samples. Its report distinguishes
authenticated coverage, network disconnection and changes in client count. An
open server socket alone does not start its clock: the live avatar, game
timeline and loaded-map readiness must also be present. Unobserved intervals
are excluded from authenticated coverage. An idle authenticated session and
synthetic allocation stress do not reproduce every
crowded-room or skill workload. No private bot files, account labels, room names
or packet bodies belong in the committed endurance evidence.

## Attribution

The GPL-3.0 engine comes from
[GrimCodex Ruffle](https://github.com/zsxbb/grimcodex-ruffle), by zsxbb and its
contributors, and Ruffle's MIT/Apache-2.0 components. winit retains its original
notices. See [source and distribution terms](../native-runtime/NOTICE.md).
The exact upstream source URL, local patch, build recipe, and license texts ship
beside the DLL. Existing author credits and license grants are retained.
The `/join` autocomplete is inherited from this native fork's
`desktop/src/gui/join_autocomplete.rs`; it is compiled into the engine and is
not an original Exodus feature or a stock Ruffle API.
