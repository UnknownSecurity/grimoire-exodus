# Ruffle performance review and development roadmap

## Decision brief

The repository's alternate engine is **Ruffle**.
The recommended goal is smoother crowded-room combat with **all players visible
and skill animations enabled**, measured against Flash.ocx at equal visual
quality, viewport, and frame-rate cap. The current implementation establishes
compatibility, but does not yet establish a performance advantage.

Start with measurement and bridge overhead, then select renderer/runtime changes
using traces. A native Rust host is a later experiment, not the first rewrite.
Disabling animations, hiding players, or hiding the world can help diagnose cost,
but cannot count as meeting the primary goal.

This is a repository-wide integration review, using Graphify followed by targeted
source inspection across the host, ActionScript bridge, bot/game APIs, packet
dispatcher, modern UI, build, packaging, and tests. It is not a line-by-line audit
of every command or a review of Ruffle's internal Rust implementation: this
repository consumes a pinned web distribution, not the upstream Rust source.
The official AQW client and its animation implementation are loaded remotely.
Neither upstream runtime internals nor AE's complete game sources were audited.

**Evidence labels:** “observed” means verified in this checkout or its checks;
“hypothesis” means a plausible cost needing profiling; targets below are proposed
acceptance criteria, not achieved results. No live authenticated crowded-room
benchmark was performed, and no existing Grimoire process was controlled.

## 1. What is implemented

### Working-tree revalidation

Revalidated against the local working tree based on commit `82abb9c2`, including
the pending modern-shell, native-tooltip, and Vue component changes. The base
commit alone does not identify this dirty working tree. No remote fetch/merge was
performed. Existing edits were preserved. The revalidation initially changed
documentation only. P0.1 then repaired the test harness, P0.2 synchronized the
bootstrap/readiness/cap contract, and P0.3 added opt-in diagnostics. Existing bot
serialization and synchronous bridge contracts remain in place.

| Finding | Current verdict |
| --- | --- |
| F1: missing performance evidence / broken modern smoke | P0.1 test repairs completed; P0.3 counters and report workflow implemented; authenticated animation performance evidence still needed |
| F2: synchronous bridge overhead | P1.2 batches explicit scalar-read evaluations and acknowledges safe scalar option transitions; real crowded-room impact remains unmeasured |
| F3: callback limits and overload behavior | Source behavior unchanged; byte budget and cooperative time-slice limitations remain |
| F4: Ruffle configuration / renderer evidence | P1.1 adds validated options and a sanitized startup-backend observation; GPU/presentation and authenticated effect-fidelity evidence remain open |
| F5: packet observation / polling | Source behavior unchanged; no measured bottleneck or verified duplicate packet route |
| F6: asset buffering / no-store | P2.1 streams bounded bodies/runtime files and adds a default-off, per-client public memory-cache experiment; loading/frame-time impact remains unmeasured |
| F7: background / shared-shell contention | P2.2 fixes hidden shared-frame continuity and adds shorter background callback turns plus reversible idle caps; real multi-client performance remains unmeasured |
| F8: upstream AVM2 / rendering / GC | Still profiling candidates, not established runtime defects |
| F9–F11 | P0.2 implemented: matching rebuilt bootstrap, explicit callback readiness, and acknowledged stage caps; live loading checks pass on both engines |
| Added F12 | P1.5 bounds shell admission, yields request turns and coalesces state publication; synthetic fairness passes, live crowded-room impact remains unmeasured |

Fresh check results and limitations are in section 5. The central conclusion
remains: there is no measured basis yet for claiming Ruffle beats Flash with
crowded-room skill animations enabled.

```mermaid
flowchart LR
  B[Bot and game APIs] --> F[Flash facade / IFlashBridge]
  F --> A[ActiveXFlashBridge / Flash.ocx]
  F --> R[RuffleFlashBridge / UI-thread script invocation]
  R --> W[WebView2 page or modern-shell child frame]
  W --> E[Ruffle JS and WASM / AVM2 and renderer]
  E --> S[Grimoire bootstrap SWF / official AQW SWF]
  S --> H[ExternalInterface / synchronous host object]
  H --> Q[Ordered callback queue / UI-thread drain]
  Q --> P[Proxy and packet handlers]
  E --> L[Loopback HTTP and WebSocket adapter]
  L --> N[Official assets and selected game endpoint]
```

The arrows show call/data routes, not independent threads. Browser rendering,
WinForms work, and networking have different scheduling boundaries.

| Area | Evidence / current behavior | Performance implication |
| --- | --- | --- |
| Runtime | `exodus.ps1`, `RuffleEngineAvailability.cs`: official npm package 0.7.1; archive and individual files pinned | Reproducible baseline; upgrades require matching allowlists, manifests, and tests |
| Host | `Root.MultiClient.cs`, `RuffleFlashBridge.cs`, `IRuffleFrameHost.cs` | Classic UI creates a WebView per Ruffle session; modern UI reuses the shell through named frames |
| Browser page | `app/Resources/Ruffle/index.html` | Explicit Ruffle bootstrap flag, main-thread background mode, error-only logging, no explicit quality or preferred renderer |
| C# → game | `InvokeAsync`, `RuffleInvocationQueue`, synchronous adapter | One UI-issued script per bridge; migrated UI reads await results; legacy UI callers retain pumping compatibility waits |
| Game → C# | Page callback wrappers, `Dispatch`, `DrainHostCallbacks` | Every outgoing callback synchronously calls a host object; most processing is subsequently deferred |
| Packet path | `Root.as`, `Proxy.cs` | SmartFox debug enabled for packet observation; filtering and dispatch remain necessary even with capture UI off |
| Presentation | `ApplyFlashPresentationSettings` in `Root.MultiClient.cs` | WMode and Quality2 preferences configure ActiveX only; they do not tune Ruffle |
| Frame-rate policy | `ApplyClientFrameRatePolicy`, `ClientOptionState`, `Root.setFPS` | Additive SetFrameRate acknowledgement records the actual stage cap; up to four initial attempts; legacy SetFPS and bot ownership retained |
| Modern UI | `ModernShellHost.cs`, `Root.ModernShell.cs`, `desktop-ui/src/App.vue`, `styles.css` | State constructed every 500 ms and compared before sending; inactive frames retained and CSS-hidden |
| Deployment | `Grimoire.csproj`, `exodus.ps1`, existing engine plan | WebView2 SDK pinned; Ruffle payload copied into builds; Flash remains default/fallback |

Source roots in this table are repository-relative. C# client files are under
`app/Grimoire.Clients/`, UI partials under `app/Grimoire.UI/`, modern host under
`app/Grimoire.UI.Modern/`, and ActionScript under `game-client/AS3/grimoire/`.

The current shell reuses a browser surface; that alone does not prove that all
frames share one renderer process or execute in parallel. Measure actual browser
process topology. The desktop retains its x86/Prefer32Bit contract for ActiveX;
changing the whole application to x64 is not a safe Ruffle performance switch.

## 2. Findings, in development order

### F1 — Acceptance test repaired; performance evidence remains open

**Observed:** existing tests cover bridge values, session ownership, loopback
transport, loading, and UI yielding. They do not measure crowded-room animation
frame times or compare with Flash. `RuffleBridgeResponsivenessSmoke.cs` uses 24
synthetic callbacks with a 1 ms handler and allows a 100 ms heartbeat delay.
Passing is useful correctness evidence, not evidence of smooth 30/60 FPS combat.

The original review observed two timeouts with
`The Modern UI request never received a native response.` Before P0.1 the official
test failed earlier: `Test-ModernRuffleUiResponsiveness.ps1` compiled
`ModernShellHost.cs` directly but omitted its new `ModernTooltipPresenter.cs`
dependency, producing CS0246. The main application build included that dependency
and succeeded, while the combined Ruffle suite failed at test compilation.

Controlled probes in ignored `app/obj/ruffle-revalidation/` left production and
tracked test files unchanged. Including the tooltip source in the probe compile
reproduced the original timeout. Serving the same synthetic top-page fixture
through `https://grimoire.local/Shell/index.html` via WebView2 virtual-host mapping
then passed three runs (103–130 ms, under the test's 750 ms limit). Production
origin validation was unchanged. This confirms that the original loopback fixture
was rejected by `IsTrustedDocument` before action execution. It does not establish
production behavior under combat, concurrent callbacks, or multiple live games.

**P0.1 completed:** the test compiler includes and validates the tooltip source.
The harness writes a synthetic shell fixture under its isolated test profile,
calls the production `InitializeAsync`, and completes the real `ui.ready`
handshake at the trusted shell URL. It no longer forces private readiness fields
or manually wires the positive-path browser events. The shared-frame response
must still contain the expected value and arrive within the existing 750 ms limit.

A separate test WebView supplies real message event arguments from the loopback
origin to the production request handler. The request is first validated as an
otherwise valid protocol request; synchronous assertions verify that it is
neither queued nor executed. The production origin guard is unchanged. Private
reflection is retained only for this negative boundary probe, not initialization.
Both standalone and combined official tests pass. Broader combat, paint/input,
callback-burst, and multi-client measurements remain future validation work.

### F2 — Synchronous boundary crossings are a likely avoidable cost (P1)

**Before P1.3:** the page forwarded every outbound callback via
`hostObjects.sync.grimoire.Dispatch(name, JSON.stringify(args))`. `Dispatch`
parses a JArray and materializes CLR arguments before queuing notifications.
The browser still waits for that host-object call to return. Deferring handler
work avoids a known re-entry deadlock, but does not eliminate this crossing.

Before P1.4, the reverse direction used `InvokeOnUi` to serialize an envelope, quote it into a
script, awaits an ExecuteScriptAsync result through a pumping wait, decodes a
JSON string, and parses the response object. `WaitForUiTask` calls
`Application.DoEvents()` and `Thread.Sleep(1)` until completion, with a 15-second
timeout. The marshalling `Control.Invoke` and time spent waiting to reach the UI
thread were outside that script timeout. Timeouts also do not cancel JavaScript
already issued; a late side effect needs consideration before retrying a command.

P1.4 now uses a bounded per-bridge invocation FIFO with an admission-to-result
deadline shared by async and compatibility callers. Location refresh and pad
reads await results on the modern shell, and classic dropdown reads also await
Ruffle. Cancellation does not release an issued script's slot prematurely; an
issued timeout is terminal and late results are ignored. Run/session ownership
and the remaining synchronous paths are detailed in the [async UI guide](ruffle-async-ui.md).

**Hypothesis:** frequent state reads and packet notifications compete with game
execution and UI handling. A busier room may increase both animation work and
bridge traffic, so correlation with player count does not isolate the renderer.

**Action:** first count calls, bytes, queue delay, execution latency, and caller
categories. Add an optional small state snapshot callback for hot read sets,
instead of reading many properties through separate script calls. Keep snapshots
session-owned, with explicit freshness and invalidation at login, room changes,
death, disconnect, and run replacement. Never cache command side effects.

The original proposal was to prototype a bounded, ordered batch route
using web messages. Keep `modifyServers` synchronous because it changes the login
response on the same ActionScript stack. Specify sequence numbers, per-session
ownership, byte/count limits, overflow behavior, ordering relative to immediate
callbacks, disposal, and plugin event parity before migrating any callback.
Web-message handling for a child frame must use the appropriate frame API and
validate its trusted document; it must not forward through an unvalidated parent
message listener. Batching is an explicit bridge migration, not a blanket change
to ExternalInterface semantics. Microsoft recommends reducing chatty host-object
traffic and considering web messages for communication. [WebView2 performance guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance)

**P1.3:** no-return notifications now use a bounded ordered batch with synchronous
host-object admission and acknowledgements. This reduces crossings while keeping
the current scoped host binding and immediate return contracts. The asynchronous
web-message proposal remains open. The [batching contract](ruffle-notification-batching.md)
defines sequence ownership, atomic admission, barriers, overload cancellation,
plugin parity and the direct-mode benchmark control.

Keep the existing synchronous bot ABI. New internal async entry points can let UI
event handlers await completion; background compatibility callers can use a
serialized adapter with lifetime cancellation. Preserve UI-thread WebView access
and re-entry guards while gradually reducing pumping waits. Microsoft documents
the STA requirement and reentrancy hazards. [WebView2 threading model](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/threading-model)

### F3 — Queue memory has a payload budget; handler time remains cooperative (P1)

**Observed:** the callback queue permits 4,096 entries, drains at most 32 callbacks
or approximately 8 ms per slice, and yields with a delayed continuation. The clock
is checked **after** each callback; one expensive handler can overrun the slice.
Each drain invokes bridge events and `Proxy.LogPackets` on the UI thread.

Before P1.3, the message limit was 4 Mi characters per incoming callback, while
queue capacity was measured only in entries. This provided no practical aggregate
payload budget. Multiplying the limits produced a theoretical multi-gigabyte character volume
before parsed-object overhead; it is not an observed allocation, but shows why
entry limits alone were insufficient. Overflow threw and `Dispatch` caught it,
so a rejected callback could be lost with a diagnostic; that was not backpressure.

P1.3 adds an 8 Mi-character aggregate payload budget alongside the entry limit
and a terminal, owner-scoped overload state. Parsed-object overhead and expensive
handlers remain concerns; use queue age, handler duration and repeated workload
measurements to assess them.

**Next:** use queue depth, estimated retained characters, oldest age, handler
duration, and rejected-entry counters to assess the P1.3 budgets and overload
policy. Preserve ordered gameplay events; do not silently drop them or
keep increasing the queue. Redundant visual telemetry may be coalesced only after
its semantics are separated. Move only pure parsing of immutable data to workers
if measured, and apply results in sequence on the owning session/UI context.
Do not move arbitrary handlers or plugin callbacks to a thread pool.

Use measured scheduling budgets: 8 ms is already a material part of a 16.67 ms
60-FPS interval. Reducing it blindly can increase state latency. Evaluate fairness
across sessions, not just one queue in isolation.

### F4 — Ruffle renderer diagnostics added in P1.1; performance evidence open

**Before P1.1:** the Ruffle page did not specify `preferredRenderer` or `quality`;
the visible desktop rendering preferences applied to ActiveX. There is no
crowded-room evidence identifying the selected Ruffle backend, hardware versus
software rendering, GPU cost, or the effect of resolution/DPI.

**Action:** add diagnostic-only reporting of the actual selected backend when
supported by the pinned build, runtime identity, effective frame cap, viewport
pixel dimensions, and device scale. A requested backend is not proof it was used.
Keep detailed driver/process diagnostics local and report only aggregate results.

Benchmark automatic selection against supported candidate backends and quality
levels. Upstream documents WebGPU, wgpu-WebGL, WebGL, and Canvas as possible
backends and describes backend preference as a testing option; do not hard-code
WebGPU as universally faster or assume current documentation exactly matches
0.7.1. Revalidation found `preferredRenderer`, `quality`, `frameRate`,
`backgroundExecutionMode`, and the four backend enum strings in the local pinned
`ruffle.js`. Its exposed player API also includes `loadedConfig`. This confirms
configuration names, not that every backend works on a particular machine.
Renderer debug information exists internally in the bundle; an internal field
is not a supported public diagnostic API. `loadedConfig` alone does not prove
the backend selected after fallback or the effective stage frame rate.
[Ruffle load options](https://ruffle.rs/js-docs/master/interfaces/Config.BaseLoadOptions.html),
[Ruffle render backends](https://ruffle.rs/js-docs/master/enums/Config.RenderBackend.html)

**P1.1:** validated renderer and quality preferences now reach both Ruffle load
configuration layers for new clients. A version-specific, allowlisted startup
announcement adapter records the backend that actually initialized and flags an
explicit-request fallback. It restores console behavior after load and never
exports raw logs or driver identifiers. Unknown evidence remains unknown.
See [renderer diagnostics](ruffle-renderer-diagnostics.md) for the pinned-source
basis, report fields, privacy boundary and benchmark procedure. This resolves
configuration/initial-backend observability, while hardware acceleration and
authenticated animation improvement remain unmeasured.

Ship engine-specific settings with validated values and automatic fallback only
after A/B tests. Keep a full-quality parity benchmark separate from an optional
lower-quality performance preset. Lower antialiasing or render resolution may
reduce GPU work; it cannot fix AVM2 script CPU work by itself. Raising a frame cap
increases the work demanded and does not establish higher performance.

### F5 — Packet observation and polling deserve attribution (P1/P2)

**Observed:** `Root.as` forces `Game.sfc.debug = true` because the current packet
observation path depends on it. `onPacketDebug` updates login state, filters the
message, and calls the host. `isInventoryLoadedPacket` performs string
normalization. `Proxy` already builds command-handler indexes, so repeating
handler discovery optimization would miss the current implementation.

The options loop has a configurable delay with a 1 ms floor, performs game
property reads, and may issue writes. Its default timer is 250 ms, not 1 ms.
`Player.cs` and `World.cs` expose many bridge-backed reads; `Proxy.ClientExecute`
also polls login/UI state. Disabled packet capture UI does not disable essential
packet handling. The modern shell constructs and serializes a bootstrap every
500 ms before equality suppression, but inspected bootstrap fields mostly use
session state; it should not be described as polling every game property.

**Action:** attribute calls to bot, options, UI, and packet-handler activity. Apply
changes only on option transitions where semantics allow; use small coherent
snapshots for related reads. Measure SmartFox debug/filtering separately. A
structured alternative to debug strings must first preserve observation coverage,
direction, ordering, login transitions, plugin events, and packet tooling. Do not
switch debug off and lose bot state. Do not assume legacy `packet`, debug, and
`pext` routes all deliver duplicates without verifying which listeners are active.

### F6 — Asset transport can create load spikes and allocation pressure (P2)

**Before P2.1:** `ProxyOfficialGameRequestAsync` buffered an entire upstream response
in MemoryStream (up to 64 MiB) and calls `ToArray` before responding. Runtime
files are read with `File.ReadAllBytes` on each request. The connection semaphore
permits 24 handled connections including long-lived socket tunnels. The adapter
emits `Cache-Control: no-store` in `WriteResponseAsync`, so persistent browser
profiles alone do not establish effective asset caching. Response validators are
copied, but request validators are not forwarded by the inspected proxy path.
WebSocket relay also creates per-read/per-frame arrays and copies.

**Hypothesis:** first encounters with cosmetic/skill assets and room changes may
cause allocations and stalls. This is a stronger candidate for loading stutter
than for persistent slowdown once all room assets are warm.

P2.1 now streams through 64 KiB buffers with a 64 MiB entity ceiling, explicit
HTTP framing and cancellation. Its optional public cache stays in memory,
isolates clients and requires cookie-free static requests plus explicit public
freshness. Resident/capture/reader payloads have bounded quotas, and local
responses retain no-store. Persistent disk caching and broader sharing remain
separate experiments. See the [asset contract](ruffle-asset-streaming.md) for
eligibility, deadlines, metrics and the remaining performance/soak gates.

**Next:** separately benchmark cold and warm asset paths, including hit eligibility
and transfer/GC timing. P2.1's memory-only experiment avoids new filesystem state;
any later persistent cache must use AppPaths and explicit invalidation. Keep
public classification and cookie/client isolation when evaluating broader
eligibility or sharing. Preserve no-store on private routes. No shared-cache
performance conclusion follows from the current per-client fixture.
Pool relay buffers only if allocation traces justify the complexity; retain frame
validation and ownership until each async write finishes. NoDelay is already set
on local and game TCP clients, so enabling it is not a new optimization.

### F7 — Hidden frames and multi-client contention need their own matrix (P2)

**Observed:** modern UI retains child frames and displays only the active frame;
Ruffle background mode is explicitly mainThread. CSS hiding is not evidence of
zero CPU work or independent scheduling. Existing frame-rate policies preserve
running-bot behavior and throttle eligible inactive clients.

P2.2's two-real-client fixture reproduced stalled frames/timers/socket echoes
under the former display/visibility hiding. Opacity-based hiding now preserves
those contexts, with inert input and retained iframe identity. Native background
callback turns are shorter, and opt-in Ruffle caps restore the acknowledged
pre-policy rate on tab/bot transitions. See the [P2.2 contract](ruffle-background-policy.md).

**Action:** compare classic standalone WebViews with modern shared frames at one
and multiple sessions. Measure foreground p99 frame time, memory of the entire
browser process tree, background CPU, packet delay, and return-to-tab response.
Reduce background rendering only where simulation, timers, network processing,
bot state, and reconnect remain correct. Suspending a running game's browser or
lowering simulation FPS can affect more than rendering. Background execution
configuration describes hidden-tab behavior, not automatic multicore AVM2.
[Ruffle background configuration](https://ruffle.rs/js-docs/master/interfaces/Config.BaseLoadOptions.html#backgroundExecutionMode)

### F8 — Crowded animation costs may require upstream work (P2/P3)

**Hypotheses to distinguish:** AVM2 frame scripts and event listeners; display
list traversal; vector tessellation; masks, filters, and blend-mode intermediate
surfaces; texture upload/cache churn; transparent overdraw; and garbage collection.
These are profiling candidates, not defects established in this audit. GPU-backed
rendering cannot by itself remove CPU game-script cost.

P2.3 adds a pinned 0.7.1/0.8.0 comparison and a synthetic avatar/skill vector
fixture. The candidate's repeated offscreen cadence did not establish a win, so
the production pin and updater payload remain 0.7.1. Frozen previews match for
the captured phase. See [results and limits](ruffle-runtime-comparison.md);
this does not attribute a specific AVM2/render/GC bottleneck in actual AQW.

P3 now adds test-only sampled Rust/Wasm stacks, bounded browser trace aggregates,
handler timing and diagnostic scene variants. The repeated fixture matrix points
to rendering/filter work as the first investigation; it does not establish the
same bottleneck in actual AQW. See the [profile, reproduction and limits](ruffle-bottleneck-profile.md).

If traces identify Ruffle internals, use a local upstream checkout/build as a
separate experiment. Inspect the matching revision's `core/src/avm2`, display
objects/player loop, `render/wgpu`, `render/webgl`, `web`, and GC ownership paths;
verify layout against that revision. Seek opportunities such as reducing repeated
work, avoiding temporary allocations, better cache lifetime/invalidation, or fewer
render-state transitions only where traces show cost. Display ordering, masks,
blends, script side effects, and invalidation must remain correct.

For AE collaboration, provide a minimal redistributable animation fixture and
profile showing effect count, scaling, masks/blends, and dominant stacks. Changes
to AE animation authoring, frame scripts, or effect creation belong with AE's
sources. Do not claim Grimoire can optimize unavailable source. AE publicly
described evaluating Ruffle and a promising memory-leak fix in February 2026;
that historical report is not evidence of a current completed adoption or a leak
in this checkout. [AE's February update](https://game4.aq.com/gamedesignnotes/date/2026/02)

### F9 — Bootstrap mode and runtime artifact synchronized in P0.2

**Before P0.2:** `Root.as` set `isRuffleHost` only when
`loaderInfo.parameters.grimoireRuffle == "1"`. This controls byte-loading of the
official client, asset-path restoration, and whether the bootstrap removes itself
from its parent after loading. The shipped host page loads `client.swf` without
that parameter in either its URL or a `parameters` option. `HostBridge` detects an
external host through `ExternalInterface.available`, which is expected to be true
in this integration. Thus the page does not explicitly select the intended
Ruffle-specific source path. This is a source-contract mismatch, not proof of a
live login failure; the current checked-in SWF's exact branch execution was not
instrumented or decompiled in the earlier review, and the earlier standalone
loading test passed.

**P0.2:** inspection of the checked-in compressed SWF found the old callback names
but no `grimoireRuffle` constant, confirming an additional source/runtime mismatch.
The page now supplies `parameters: { grimoireRuffle: "1" }`. The Flash Player SWF
was rebuilt from source with Apache Flex and playerglobal, checked in, and its
`exodus.ps1` SHA-256 pin updated. No AIR-targeted runtime or downloaded tools are
included in the application payload. A small build helper and tool-input hashes
are documented in `game-client/README.md`.

The versioned acknowledgement reports Ruffle mode, byte loading, and the actual
public game asset base. The Ruffle host rejects an acknowledgement with the wrong
mode or asset base. Live standalone loading tests now assert this acknowledgement
and callback re-entry. Full authenticated login, post-login assets, reconnect and
real shared-host gameplay remain manual acceptance gates.

**Original action (implemented for standalone loading):** add a diagnostic assertion for actual bootstrap host mode and asset
origin. Establish whether the current runtime intentionally uses the legacy load
branch. Compare flag-off and flag-on loading in controlled standalone and shared
hosts before changing defaults. Validate loading, login, post-login assets,
display hierarchy, and reconnect. Do not silently add the flag as a performance
fix: it changes loading and hierarchy behavior. If source changes are needed,
publish and pin the matching desktop SWF.

### F10 — Callback readiness separated from download completion in P0.2

**Before P0.2:** `Root.onProgress` reported download percentage; initialization and
`Externalizer.init` happen separately in `onComplete`. `ClientSession` changes its
state to Ready as soon as progress reaches 100. `bridgeReady` in the page marks
bridge navigation readiness after Ruffle's load promise, not an explicit AQW
callback-registration acknowledgement. `WebView_NavigationCompleted` also sets
`navigationReady` on standalone hosts. These are distinct milestones, currently
conflated by callers.

The earlier load smoke invoked `Username` from a deferred synthetic debug
callback and fails reported FlashError events, but does not assert a meaningful
return value. The host page normalizes an undefined return to null; that alone
cannot distinguish callback readiness from a no-value result. The test also
depends on timing after the progress event. Its pass is real loading/re-entry
evidence, not a complete deterministic readiness proof.

**P0.2:** the rebuilt bootstrap registers all callbacks, sets its readiness flag,
then sends a version-1 `gameReady` acknowledgement. The built-in engine bridges
implement an additive `IGameReadyBridge` capability; the existing `IFlashBridge`
ABI is unchanged. Their sessions wait for the explicit acknowledgement, rather
than download percentage, to enter Ready. The native event is deferred until the
ExternalInterface host call has returned, preventing synchronous re-entry.
Readiness observers also run inside the owning ClientSessionContext, including
the deferred ActiveX path; a regression assertion covers that session boundary.
`GetBridgeStatus` provides a non-secret readback. Faulted/disposed sessions cannot
be resurrected by late progress or readiness events. Older third-party bridge
implementations retain the prior progress contract through the optional capability.

The updated live Ruffle smoke waits for session readiness and requires a meaningful
versioned readback; the Flash smoke also waits for the bootstrap acknowledgement.
Synthetic checks cover delayed readiness, invalid schema/version/asset base,
session separation, late faults and disposal.

**Action:** distinguish document loaded, player created, download complete,
bootstrap callbacks registered, and authenticated game state. Use an additive
versioned non-secret readiness probe after callback registration; test delayed
registration and a late loading failure. Do not use a username/password getter as
the readiness contract. Keep progress display and legacy behavior compatible,
and do not start a bot or change a live session's engine on a progress event.

### F11 — Effective stage cap acknowledged before caching in P0.2

**Before P0.2:** `ApplyClientFrameRatePolicy` issued
`session.FlashBridge.Call<object>("SetFPS", effectiveFrameRate)` and then records
`LastAppliedFramesPerSecond` unconditionally. Ruffle's Call API catches failures
and returns a safe default. The next application of an identical policy can
therefore skip retrying a failed request. The initial policy waits 500 ms after
ready, which reduces timing risk but does not prove acknowledgement. The same
method is shared with Flash, so any fix needs both-engine coverage.

The policy's unmanaged fallback desired rate is 24, optional custom settings have
their own defaults, and bot ownership may bypass the policy. Neither the options
default of 60 nor the host's requested rate proves the actual game rate. This
matters directly to a fair Flash/Ruffle comparison.

**P0.2:** additive `SetFrameRate` applies a requested cap and returns the same
versioned status with the actual stage rate. The host records
`EffectiveFramesPerSecond` separately from the desired target. It updates
`LastAppliedFramesPerSecond` only after a matching readback; missing and mismatched
results remain eligible for retry. Initial policy application permits at most four
attempts spaced by a 500 ms UI timer. That timer stops while a script call pumps
messages and checks for teardown before rescheduling. Request generations prevent
an older result from overwriting a newer request. Session disposal/faults reject
late replies. Existing bot ownership and inactive-client selection rules remain.

Legacy `CmdSetFPS.FPS` serialization and `SetFPS` remain intact. The command keeps
its explicit per-client target while using acknowledged updates on built-in
bridges; older third-party bridges still receive SetFPS without a fabricated
effective-rate acknowledgement. A live test exposed that the old SetFPS tried to
write to an unavailable login-screen update feed before changing the cap. The
stage update now precedes that optional notification, whose failure cannot block
the change. Both real engines acknowledge 30 and 60 FPS caps at the login screen.
These are stage configuration values, not achieved rendering FPS.

**Action:** introduce an additive success/effective-rate result or a verified
stage-rate readback, update the remembered value only on confirmed success, and
make retries bounded and lifetime-aware. Test failure, delayed readiness, bot
start/stop, active-client switches, and disposal. Record requested cap, effective
cap, and achieved cadence separately in every performance result.

### F12 — Shared-shell ingress and scheduling bounded in P1.5

**Before P1.5:** the Ruffle callback queue was bounded, but
`ModernShellHost.pendingRequests` is an ordinary Queue without an admission count
or aggregate byte limit. Valid UI requests are enqueued then dispatched through
BeginInvoke. Protocol validation limits individual message size; that is not a
queue-size limit. The TypeScript bridge also tracks outstanding requests until
response or timeout, with no overall admission cap. This is separate from F3.

P1.4 adds an optional async application boundary: selected location reads yield
the native UI loop while the dispatcher keeps shell request/response order.
Document replacement/disposal cancels stale actions and suppresses their replies.
This does not bound shell ingress or let later shell actions overtake a slow
request.

P1.5 now caps browser/native outstanding requests at 64 and 2 Mi message
characters, including native active work. It rejects overload before execution,
expires stale queued actions, yields after short request turns and coalesces
state publications. The trusted shared-frame fixture verifies that native
Ruffle callbacks and shell actions both progress while backlogged, with FIFO
callbacks/responses and UI ticks. See the [scheduling contract](ruffle-shared-shell-scheduling.md)
for limits, error semantics and cooperative-fairness limitations.

New tooltip actions use the shell request route, but `App.vue` selects the native
tooltip renderer only while the game is shown and a Ruffle frame is **not** shown.
Tooltip actions now skip full state publication, and repeated identical native
tooltip payloads are suppressed. These are useful safeguards: do not attribute
native-tooltip request spam to visible Ruffle gameplay without evidence. With
Ruffle visible, HTML tooltip animation/layout remains part of the shell workload.
Neither path has been shown to be a crowded-room bottleneck.

**Next:** use pending-request depth/age, rejection and scheduling counters to
measure shell actions separately from game callbacks. Tune admission and turn
budgets using repeated traces. Coalesce replaceable viewport/tooltip updates only
where lifecycle semantics allow; preserve user command order. Add benchmark cases
for idle shell, tooltip/navigation interactions, and reduced-motion settings.
The native tooltip smoke cannot validate this integration: it tests a synthetic
native control, not a live shared Ruffle frame.

## 3. Benchmark plan: define “surpass Flash” fairly

Use Release builds for performance decisions; Debug checks below establish
functionality only. Record the exact Grimoire commit, bootstrap hash, official
game version, Ruffle package/revision, WebView2 runtime version, engine, renderer,
quality, effective cap, game viewport pixel size, and DPI. Compare on the same
machine/power conditions with equivalent visual content. Do not publish local
profile paths, account/room identities, packet bodies, or raw private traces.

| Dimension | Initial controlled cases |
| --- | --- |
| Engine/host | Flash + same shell; Ruffle + same shell; additional classic/shared-frame diagnostic comparison |
| Room load | Solo; moderate group (for example 5); crowded group (for example 10+ where supported) |
| Activity | Idle avatars; repeated combat with skill effects enabled; sustained overlapping effects |
| Visibility | All players and effects on for primary comparison; effects-off and players-hidden as diagnostic controls |
| Frame cap | Same native/configured cap first; optional equal 30 and 60 targets where supported |
| Surface | Default 960×620 app window with measured game viewport; higher DPI/resolution separately |
| Bot/host traffic | Manual baseline without bot; repeatable bot/options activity; packet capture separately |
| Clients/cache | One visible client first; foreground plus inactive sessions; cold load versus warm steady state |
| Hardware | Integrated-GPU and discrete-GPU test machines, reported without machine identifiers |

Use a staged matrix rather than multiplying every dimension initially. Establish
one parity baseline, locate the bottleneck, then expand the cases affected by the
candidate change. For live rooms, record aggregate population/effect load over
time; changing occupants and cosmetics are confounders. Prefer AE-approved
controlled sessions and synthetic fixtures for repeatability. Alternate engine
run order, warm up for 60 seconds, capture 120 seconds, and repeat at least three
times per primary case. Retain per-run values and ranges, not just one average.
Add a 30-minute soak plus repeated join/leave cycles to study retention.

Measure these separately:

| Metric | How / interpretation |
| --- | --- |
| Frame-time p50/p95/p99, frames over budget, stalls >100 ms | Engine frame/presentation trace; use the same definition across engines |
| Actual game update cadence | Small synthetic fixture or opt-in bootstrap probe; a cap is a request, not achieved FPS |
| Browser requestAnimationFrame intervals | Browser scheduling diagnostic only; it does not prove a new SWF frame was presented |
| Input-to-visible-response p95 | Consistent test input and presentation measurement; separate network-dependent acknowledgments |
| CPU and GPU time | Profile Grimoire and WebView2 process tree; per-core CPU, GPU engine activity, render/main-thread stacks |
| Bridge cost | Calls/sec and bytes/sec by fixed category, UI enqueue wait, script round trip, timeouts and re-entry rejections |
| Callback backlog | Depth/bytes, oldest age, handler duration, rejection count, ordering errors |
| Memory/GC | Private bytes/working set across host and browser, managed allocations/GC, retained-memory trend after repeated cycles |
| Assets/network | Aggregate request latency, bytes, cache behavior, relay delay; separate cold load from animation steady state |

Use bounded aggregate histograms and counters in any new diagnostic code. Keep
raw profiler captures local; CPU stacks, heap snapshots, and browser traces can
contain secrets. Diagnostic DevTools access should be opt-in and scoped to the
trusted local content; production currently disables DevTools. Use ETW/Windows
profiling and WebView2/Edge tools as appropriate. [Microsoft profiling guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance)

At 30 FPS the nominal frame interval is 33.33 ms; at 60 FPS it is 16.67 ms. CPU,
GPU, and presentation work can overlap, so do not blindly add independent timing
counters. Identify the critical path.

**Proposed release gates:**

1. Pass compatibility and live functional acceptance with animations on: login,
   joining, combat/cooldowns/targeting, death, drops/quests, reconnect, multi-client
   ownership, and representative repository GBots. Repair the modern smoke first.
2. At matched visual fidelity and cap, reduce crowded-combat p95 and p99 frame
   times by a meaningful predeclared margin (initial proposal: at least 20%)
   against Flash, beyond observed run-to-run variation. If both engines meet the
   cap, compare missed-frame rate, responsiveness, and resource cost instead.
3. Target at least 95% of frames inside the selected frame interval, with a
   declared tolerance for instrumentation and pacing; report 100 ms stalls.
   No material input-latency regression (initial proposal: no more than 10%).
4. Zero ordering/session-isolation errors and zero dropped essential callbacks.
   Backlogs must drain after bursts rather than grow throughout combat.
5. No unbounded retention in soak/repeated-room tests. Report memory and CPU/GPU
   tradeoffs even when frame time improves; declare a supported hardware envelope.

The comparison sheet should have columns for scenario, engine/host, visual
settings, cap, p95/p99 frame time, missed-frame percentage, input p95, CPU/GPU,
memory, bridge rate/queue age, repeat range, and functional pass/fail. Populate it
only with measured results. Absolute “no lag with any number of players” is not a
testable guarantee; define a supported population and hardware envelope.

## 4. Implementation backlog and decision gates

| Order | Deliverable / files | Completion evidence | Effort / dependency |
| --- | --- | --- | --- |
| P0.1 — complete | Repair compile inputs and trusted-origin modern smoke fixture in `tests/Test-ModernRuffleUiResponsiveness.ps1` and `tests/ModernRuffleUiResponsivenessSmoke.cs` | Official suite passes; production initialization and handshake exercised; invalid-origin request neither queued nor executed | Test-only change; legacy GBot compatibility passes |
| P0.2 — complete | Establish bootstrap mode, deterministic callback readiness, and effective frame cap (F9–F11) | Rebuilt/pinned SWF; real Flash and Ruffle readiness and 30/60 FPS cap readbacks; Debug/Release synthetic failure/retry/isolation tests | Performance and authenticated gameplay acceptance still separate |
| P0.3 — instrumentation complete | Opt-in aggregate performance counters in bridge, callback queue, local host, shell and rebuilt SWF; bounded JSON reports and comparison utility | Both engines emit stage/bridge counters; Ruffle also emits browser cadence; controlled parity benchmark and attributed presentation trace remain acceptance work | Use the capture guide before selecting a P1 optimization |
| P1.1 — options implemented | Ruffle-specific renderer/quality preferences, immutable client load options and startup-backend/fallback evidence in reports | Synthetic backend/fallback and settings checks pass; authenticated visual fidelity and performance improvement remain acceptance work | Use [diagnostic options](ruffle-renderer-diagnostics.md) to measure candidates |
| P1.2 — implemented | Additive scoped hot-state snapshot and transition-only scalar writes, rebuilt/pinned SWF | Compiled fixture: two reads become one Ruffle crossing; Flash remains direct; acknowledgement, freshness, cancellation and legacy compatibility checks pass | Authenticated parity/performance acceptance remains open; [contract](ruffle-hot-state.md) |
| P1.3 — implemented | Ordered notification batches with synchronous admission/ACK, count/character budgets and terminal owner cancellation | Synthetic crossing reduction, FIFO/plugin parity, bounds, real-page re-entry and trusted shared-frame checks | Authenticated frame-time benefit remains unmeasured; [contract and A/B guide](ruffle-notification-batching.md) |
| P1.4 — implemented for location reads | Internal async UI operations, bounded invocation FIFO and synchronous compatibility adapter | Async/native UI yielding, mixed-caller FIFO, run cancellation, frozen args, deadlines, stale/disposed results and shared-frame request tests | Other UI operations retain compatibility paths; [scope and contract](ruffle-async-ui.md) |
| P1.5 — implemented | Browser/native request budgets, FIFO expiry/overload handling, deferred bounded dispatch turns and coalesced state publication | Production shared-frame/native-callback burst fairness, request/response order, duplicate protection, UI ticks, bounds/cleanup and frontend checks pass | Live workload tuning remains acceptance work; [contract](ruffle-shared-shell-scheduling.md) |
| P2.1 — implemented as an experiment | Bounded streaming plus default-off, per-client public memory cache with process quotas | Earlier delivery before EOF, size/framing, origin containment, cookie/client isolation, quota/expiry, cancellation and real-loader mode checks pass | Live loading benefit and soak remain acceptance work; [contract](ruffle-asset-streaming.md) |
| P2.2 — implemented with a real shared-host fixture | Live hidden iframe contexts, input isolation, shorter background callback turns and reversible acknowledged idle caps | Two real Ruffle instances retain timers/socket echoes, callback FIFO/fairness and tab return; legacy ownership checks pass | Live foreground improvement, minimize/reconnect and soak remain acceptance work; [contract](ruffle-background-policy.md) |
| P2.3 — comparison tooling implemented; candidate not promoted | Catalog-pinned 0.8.0 experiment, identical native integration, bounded vector/skill fixture and gated repeated comparisons | Frozen previews match; repeated offscreen cadence does not establish a gain over 0.7.1 | Retain default/production update payload; real crowded-room/fidelity/soak promotion gates remain; [results](ruffle-runtime-comparison.md) |
| P3 — fixture profiling implemented | Pinned Wasm stack sampling, separate collector domains, controlled scene ablations and profiler controls | Repeated fixture evidence prioritizes render/filter investigation; no production performance patch claimed | [Profile and next investigations](ruffle-bottleneck-profile.md); real crowded-room and on-screen GPU evidence remain required before upstream changes |

Effort sizes are relative planning estimates, not delivery promises. P0.1 and
P0.2 are complete; P0.3 instrumentation, P1.1 diagnostic choices, P1.2 scoped
reads/scalar transitions, P1.3 notification batching, P1.4 async location reads and
P1.5 shell admission/scheduling, P2.1 bounded streaming/cache experiment and P2.2
background continuity/fairness are implemented. Follow the
[benchmark capture guide](ruffle-benchmark-capture.md) to collect repeated
Flash/Ruffle parity runs and direct/batched Ruffle controls before selecting another later
change. Avoid a
combined renderer/bridge/cache rewrite because
it prevents attribution and makes compatibility failures harder to isolate.

A native helper can remove some browser/COM/serialization overhead and use native
networking/rendering, but adds IPC, window embedding, lifecycle, packaging and
ExternalInterface integration work. It does not inherently accelerate expensive
game scripts or overlapping effects. Compare a native fixture only after a trace
shows browser or bridge overhead remains limiting; require the same visual and
bot contracts before considering migration.

All changes must retain Flash fallback, x86 compatibility, safe GBot serialization,
ordered packets, session/run cancellation, and bounded ingress. New C# files need
explicit project entries. Changes to ActionScript callbacks require matching C#
and JS contracts and a rebuilt, checked-in, Flash-compatible SWF with updated pin.
Source edits alone do not ship; see `game-client/README.md`. P0.1 changes tests and
documentation only and does not rebuild that artifact or change bot serialization.

## 5. Checks performed for this review

### P2.3 implementation and validation

The default and candidate share a checked-in archive/member/license catalog and
version-matched renderer evidence. Isolated candidate outputs retain the exact
native integration binary. A bounded synthetic avatar/skill fixture and strict
comparison utility record repeated update cadence/CPU observations; the tested
candidate remains experimental because those measurements do not establish a
performance improvement. Production build/staging/update requirements retain
the default package, with a consistency check guarding that boundary.

Debug/Release engine, real loading, socket, session/bot isolation, protocol,
hot-state, activation and repository-controlled legacy GBot loading/round trips
pass for both packages. Release Flash/update/recovery/merge and installer
packaging pass; ICE validation used the existing fallback. Browser unit tests
pass. A synthetic post-disposal fixture was corrected to select its survivor as
production does, retaining its original timing/assertions. The
[P2.3 guide](ruffle-runtime-comparison.md) records results, exact checks and live
gameplay/presentation/soak limits. No shipped SWF or default-engine change was
made.

### P2.2 implementation and validation

Opacity-based shared-frame hiding preserves real Ruffle frame, timer and ordered
socket-echo progress while inactive and on Home. Background native callback turns
use smaller cooperative budgets, while per-client FIFO and UI ticks continue.
Opt-in idle caps restore acknowledged rates and protect running work and legacy
FPS commands, including re-entrant tab changes. No shipped SWF change was needed.
The [P2.2 guide](ruffle-background-policy.md) records scope, test commands and
remaining authenticated/minimized/reconnect/soak performance acceptance work.
Debug/Release engine, loading, socket, isolation, protocol, hot-state, activation
and repository-controlled legacy GBot loading/round-trip checks pass. Release
update/recovery/merge checks and packaging pass; installer ICE validation used
the existing fallback. Frontend typecheck/build, 25 unit tests and 19 focused
production-bundle UI tests pass. Dark/light 960×620 fixture screenshots were
inspected. The shared-host smoke warned that its isolated profile remained busy
during bounded cleanup; no running process was forcibly stopped.

### P2.1 implementation and validation

The local adapter now streams upstream bodies and pinned runtime files through
bounded buffers. A default-off public-asset experiment adds per-client memory
entries, process-wide capture/reader quotas, conservative freshness and cookie
exclusions, cancellation and aggregate diagnostics. Cache refusal leaves normal
streaming available. No ActionScript or shipped SWF update was needed.

Debug and Release builds and engine, loader (cache off/on), Flash, socket,
protocol, hot-state, session/multi-bot isolation and repository-controlled legacy
GBot loading/round-trip checks pass. Release update/recovery/merge checks and
installer packaging pass. The Release session-isolation test required an
isolated retry after its existing packet-spammer timing assertion failed; no
threshold was changed. Installer ICE validation was unavailable and used the
existing fallback. Builds used isolated output to preserve the running client.
The [P2.1 guide](ruffle-asset-streaming.md) records exact commands, limits and
benchmark instructions. Live loading benefit, crowded-room frame time and soak
remain acceptance work; no performance improvement is claimed from smoke tests.

### P1.5 implementation and validation

Native and browser admission now bound both request count and character volume.
Active requests retain capacity; duplicates and expired queued work do not
execute. Short deferred shell turns and coalesced state publication leave
opportunities for Ruffle callbacks and native UI messages while retaining FIFO
action execution. The production frontend bundle includes the browser bounds
and preserves the current working-tree features.

Debug and Release engine, real Ruffle/Flash loading, socket/protocol/hot-state,
session/multi-bot isolation, activation and repository-controlled legacy GBot
loading/round-trip suites pass. Release update/recovery/merge checks and installer
packaging pass; ICE validation required the existing fallback. Frontend typecheck,
production build, 25 unit tests and 31 production-bundle UI tests pass. The UI
tests include dark/light media emulation at 960×620; screenshots were inspected.
The [P1.5 guide](ruffle-shared-shell-scheduling.md) lists exact commands and the
remaining live gameplay/performance acceptance limits. No SWF change was needed.

### P1.4 implementation and validation

Location refresh/pad reads and classic dropdown reads await Ruffle through a
bounded per-client invocation FIFO. Synchronous callers retain their ABI and
conversion/default behavior through the compatibility adapter. Read ownership,
captured bot/worker cancellation, terminal issued deadlines and late-result
suppression protect replaced clients/runs/documents. Notification drains are
non-reentrant so a handler's compatibility wait preserves event ordering.

Debug and Release engine suites, real Ruffle async/compatibility calls, Flash
loading/activation, session and multi-bot isolation, socket/protocol/hot-state
checks and repository-controlled legacy GBot loading/round trips pass. Release
update/recovery/merge checks and installer packaging also pass; WiX ICE validation
was unavailable and the existing fallback was used. The [P1.4 guide](ruffle-async-ui.md)
lists exact commands, metrics and unmigrated paths. Authenticated gameplay,
crowded-room frame-time gains and interactive theme/dropdown acceptance remain
open. User shell artifacts and the P1.2 runtime SWF were preserved.

### P1.3 implementation and validation

Notification batching uses a document-owned sequence, atomic admissions, fixed
count/character budgets, synchronous control barriers and terminal owner-scoped
cancellation. The same-build direct diagnostic mode supports attribution. The
main SWF is unchanged from P1.2, and no GBot command or serialization model changed.
Both configurations pass the engine and legacy compatibility suites, real page
loading/re-entry, direct-mode loading, Flash activation/loading, socket relay,
session isolation and protocol checks. Release updater/recovery/merge checks
also pass. See the [P1.3 contract and validation commands](ruffle-notification-batching.md)
for the exact coverage, installer ICE limitation and remaining live-game gates.

### P1.2 implementation and validation

The rebuilt/pinned bootstrap advertises optional hot-state capability. Ruffle
uses it only in explicitly scoped synchronous wait/resource/options evaluations;
ordinary getters and Flash retain their direct reads. There is no background
sampler or snapshot retained between iterations. Mutation/notification, lifecycle
and run changes invalidate scopes, with a conservative 100 ms maximum age and
legacy fallback for unavailable/malformed responses. Unknown fields are discarded.

Animation, world-visibility and walk-speed writes use a closed acknowledged
callback that checks effective values and writes only on a transition. Native
duplicate animation/visibility UI assignments are coalesced for at most 100 ms within the same confirmed
invalidation epoch. Avatar hiding, skill-range replacement and action calls remain
forced. Walk-speed mismatches always reach reconciliation. Settings workers pin
their session/state through completion observers and recheck owner cancellation
after pumped reads; they no longer hold their state lock across initial bridge
work. Existing GBot serialized types/properties and synchronous calls remain intact.

The compiled synthetic ActionScript fixture passed on both real native bridges:
health/max-health uses one Ruffle round trip versus two Flash calls; duplicate
animation/speed assignments produce one underlying field write; world visibility
reconciles on transition; map loading/disconnection reject snapshots. It uses
synthetic game objects without account credentials. The normal official-login
probe also verifies that unauthenticated state is not admitted as a hot snapshot.

Debug and Release builds and the relevant checks pass, including
`Test-RuffleEngine.ps1` (now includes `Test-HotStatePolling.ps1`),
`Test-RuffleLoadProgress.ps1`, `Test-FlashLoadProgress.ps1`,
`Test-RuffleSocketProxy.ps1`, `Test-ModernUiProtocol.ps1`,
`Test-FlashActivation.ps1`, and `Test-LegacyGbotCompatibility.ps1` with
`-BotDirectory .\app\Bot`. `Test-HotStateBridge.ps1` passed independently in both
configurations using the reviewed compiler inputs. Release also passed
`Test-UpdateService.ps1`, `Test-StartupDiagnostics.ps1` and `Test-UpdaterMerge.ps1`.
The final `.\exodus.ps1 installer` also passed using the build script's existing
retry with unavailable WiX ICE validation suppressed. Debug, Release and installer
staging contain the exact pinned bootstrap. `git diff --check` passes.

One Debug session-isolation run hit the previously observed
`Stopping one packet spammer stalled another client` timeout before its settings
worker checks. The isolated rerun passed, and the Release combined run passed.
No spammer code or timeout threshold was changed. This is retained as an
intermittent validation limitation, not attributed to the snapshot without evidence.

No existing Grimoire process was controlled. Authenticated gameplay, complete
shared-host combat, crowded-room frame-time/presentation profiling and visual
parity remain operator-run acceptance work. The deterministic crossing reduction
does not establish a rendered-FPS improvement. Unrelated working-tree changes were
preserved. See the [P1.2 contract and counters](ruffle-hot-state.md) for limits.

### P1.1 implementation and validation

Both Settings surfaces expose Automatic, WGPU/WebGL, WebGL, Canvas and WebGPU
renderer preferences, plus Automatic/High/Medium/Low/Best quality. The native
boundary rejects unsupported values; old/malformed stored fields load as
Automatic. Each new Ruffle bridge snapshots validated load choices and injects
only allowlisted JSON into the common standalone/shared-frame page. Existing
clients, Flash rendering preferences, bot commands and GBot serialization remain
unchanged by saving these diagnostic preferences.

The pinned 0.7.1 startup announcement supplies an observed backend without
collecting raw console/debug data. Reports distinguish it from the request and
mark fallback or unavailable evidence. The public API has no selected-backend
getter; this version-specific adapter must be revalidated on a runtime upgrade.
The comparison utility supports Ruffle pairs as well as Flash/Ruffle pairs, and
does not accept unknown backend evidence as a valid parity comparison.

Live Debug probes passed for Canvas/High and WebGPU/Best. A test-only document
initialization script made WebGPU unavailable in an isolated WebView profile:
the WebGPU/High request selected `wgpu-webgl` and retained readiness, stage-cap,
re-entry and counter checks. This exercises the runtime's real fallback without
changing the installed browser, production host flags or user preferences.

At 960×620 the modern Settings controls passed save/disable/preservation checks
under dark and light OS color-scheme preferences, with screenshots inspected.
The existing surface retains its dark styling in both modes. The native Settings
form is build-checked; interactive native Settings and authenticated shared-host
gameplay were not manually exercised. No running Grimoire instance was controlled.

The production shell bundle was rebuilt from the current Vue sources, including
the unrelated pending UI work. Both color-scheme checks also passed against that
built bundle via Vite preview, rather than relying only on the development server.
Client output directories were refreshed from the rebuilt resources.

| Check | Result / configuration |
| --- | --- |
| `.\exodus.ps1 build -Configuration Debug` and `-Configuration Release` | PASS; existing compiler warnings |
| `Test-RuffleEngine.ps1` | Debug and Release PASS; includes preferences, bootstrap, capture/comparison and shared-frame responsiveness smoke checks |
| `Test-AppPreferences.ps1`, `Test-ModernUiProtocol.ps1` | Debug and Release PASS; defaults, persistence, immutable load choices, malformed values and Settings boundary validation |
| `Test-FlashLoadProgress.ps1`, `Test-RuffleSocketProxy.ps1`, `Test-ClientSessionIsolation.ps1`, `Test-FlashActivation.ps1` | Debug and Release PASS |
| `Test-LegacyGbotCompatibility.ps1 -BotDirectory .\app\Bot` | Debug and Release PASS; old-file loading and current-format round trips |
| `Test-RuffleLoadProgress.ps1` | Release Automatic/Automatic PASS; Debug Canvas/High and WebGPU/Best PASS; Release WebGL/Low and WgpuWebgl/Medium PASS |
| `Test-RuffleLoadProgress.ps1 -Renderer WebGpu -Quality High -ForceWebGpuUnavailable` | Debug PASS; real runtime fallback selected `wgpu-webgl` |
| `Test-UpdateService.ps1`, `Test-StartupDiagnostics.ps1`, `Test-UpdaterMerge.ps1` | Release PASS |
| `npm --prefix desktop-ui run build` | PASS; typecheck and production shell bundle |
| `npm --prefix desktop-ui test` | PASS; includes renderer configuration/observation/fallback/privacy fixtures |
| `npm --prefix desktop-ui run test:ui -- --grep 'Ruffle diagnostic options'` | PASS at 960×620 for dark/light OS preferences, on development and built shells |
| `.\exodus.ps1 installer` | PASS after shell refresh; existing canonical retry suppressed unavailable WiX ICE validation |
| `git diff --check` | PASS |

Configuration-specific script invocations used `-Configuration Debug` or
`-Configuration Release` as listed. The preference smoke compiles the production
preference/config sources against a test-owned storage directory under the build
output, avoiding the real application configuration. For built-shell UI tests,
set `GRIMOIRE_UI_USE_BUILD=1`; the test browser was installed in an ignored
repository-local directory selected with `PLAYWRIGHT_BROWSERS_PATH`.

These probes do not establish a faster renderer or an authenticated
skill-animation fidelity/performance result. A complete hardware/driver matrix,
manual native Settings inspection and authenticated modern shared-host gameplay
remain outside these checks. Unrelated source changes were preserved.

### P0.3 implementation and validation

`PerformanceCapture` uses fixed metric names and fixed-memory histograms; it is
disabled unless a launch explicitly requests capture. The session controller
waits for readiness/login and warmup, then stops and atomically exports one
bounded window. The export retains only aggregate numeric data and constrained
public build/game metadata. Capture never changes visibility, animation settings,
the frame cap, bot execution or the legacy serialization contract. Only generated
report names participate in the latest-20 retention limit.

Both native bridges measure public call round trips and dispatch overhead.
Ruffle adds callback queue age/retained-size observations, shell work and local
asset/socket adapter counters. The rebuilt shared ActionScript probe measures
ENTER_FRAME cadence on both engines and observes current-cell avatar visibility,
animation state and stage cap/quality. The browser probe measures rAF scheduling
separately. One-Hz process/heartbeat samples expose host contention and sampled
memory/CPU costs. These are update and host measurements, not GPU or presented-FPS
measurements; unsupported engine-specific metrics are marked in capabilities.

The following checks pass on the P0.3 sources. Configuration-specific scripts
were run with `-Configuration Debug` and/or `-Configuration Release` as shown.

| Check | Configuration / result |
| --- | --- |
| `.\exodus.ps1 build -Configuration Debug` and `-Configuration Release` | PASS; existing compiler warnings |
| `Test-RuffleEngine.ps1` | Debug and Release PASS; includes bridge/modern shared-frame responsiveness, combat approach, bootstrap readiness and performance-capture smoke checks |
| `Test-RuffleLoadProgress.ps1`, `Test-FlashLoadProgress.ps1` | Debug and Release PASS; real loading, stage-cap acknowledgement and opt-in numeric counter flow |
| `Test-RuffleSocketProxy.ps1`, `Test-ClientSessionIsolation.ps1`, `Test-ModernUiProtocol.ps1`, `Test-FlashActivation.ps1` | Debug and Release PASS |
| `Test-LegacyGbotCompatibility.ps1 -BotDirectory .\app\Bot` | Debug and Release PASS; repository-controlled old-file loading and current-format round trips |
| `Test-UpdateService.ps1`, `Test-StartupDiagnostics.ps1`, `Test-UpdaterMerge.ps1` | Release PASS |
| `Test-PerformanceCaptureComparison.ps1` | PASS; matching fixtures, animations-off rejection, missing-build-identity rejection, unknown-field privacy |
| Browser-probe Node fixture | PASS; numeric cadence aggregation and ten-minute automatic stop |
| `.\exodus.ps1 installer` | PASS; ICE validation unavailable, existing canonical retry suppressed ICE validation |
| `git diff --check` | PASS |

The recorder smoke also verifies concurrent histogram increments, default-off
behavior, capture generation isolation, malformed-batch rejection without partial
merge, timed controller stop/export and retention that preserves unrelated files.
The new C# files are explicitly included in the non-SDK project. The checked-in
SWF was rebuilt with the documented compiler inputs and its pin updated.

One Debug run overlapping installer compilation exceeded the existing callback
heartbeat limit (123 ms versus 100 ms). The subsequent serial combined suite
passed (27 ms heartbeat, 100 ms modern shared-frame response); the Release suite
also passed. No timeout thresholds or drain policy were changed. This timing
variation is another reason to keep benchmark runs free of build activity.

No authenticated crowded-room benchmark, presentation/GPU trace, or light/dark
gameplay inspection was performed. Those acceptance checks remain operator-run
work. Synthetic live loading probes establish that counters flow; they do not
establish an animation performance improvement. No running Grimoire instance was
controlled, and unrelated working-tree changes were preserved.

### P0.2 validation

The SWF was rebuilt with `game-client/Build-DesktopSwf.ps1` and the reviewed
Flash Player compiler inputs. The executable SWF tags matched on a second build;
Flex's ProductInfo timestamp changes the file hash on each publish. The checked-in
artifact and `DesktopSwfHash` identify the exact tested publish.

Debug build and the following Debug checks pass: `Test-RuffleEngine.ps1` (now
including `Test-BootstrapReadiness.ps1`), `Test-RuffleLoadProgress.ps1`,
`Test-FlashLoadProgress.ps1`, `Test-RuffleSocketProxy.ps1`,
`Test-ClientSessionIsolation.ps1`, `Test-ModernUiProtocol.ps1`,
`Test-FlashActivation.ps1`, and `Test-LegacyGbotCompatibility.ps1` with
`-BotDirectory .\app\Bot`. These tests cover real standalone loading and cap
readbacks, plus synthetic readiness, missing/mismatched replies, retry,
superseded requests, faults, disposal, readiness-observer context, session isolation
and legacy GBot round trips.

The Release build and installer build pass. WiX ICE validation was unavailable;
the existing build fallback linked the MSI with ICE validation suppressed.
No installer was launched and no existing Grimoire process was changed.

The same engine, live loading, transport, session-isolation, protocol, Flash
activation and repository GBot checks also pass with `-Configuration Release`.
Release-equivalent checks additionally pass:

```powershell
.\tests\Test-UpdateService.ps1 -Configuration Release
.\tests\Test-StartupDiagnostics.ps1 -Configuration Release
.\tests\Test-UpdaterMerge.ps1 -Configuration Release
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Release -BotDirectory .\app\Bot
```

One final combined Release run hit the existing session-isolation smoke's
`Stopping one packet spammer stalled another client` progress timeout. Its isolated
rerun passed; earlier Debug and Release runs also passed. No timeout threshold or
packet-spammer implementation was changed. This intermittent failure is retained
as a validation limitation rather than attributed to the bootstrap without evidence.

`git diff --check` passes. Existing compiler warnings remain. Standalone smoke
windows exercised the loading/callback contract; authenticated game sessions,
shared-host live gameplay, light/dark theme qualification and achieved animation
frame-time benchmarks were not exercised. The earlier isolated-profile cleanup
warning remains an environment limitation, not a reason to stop user processes.

### P0.1 validation

All commands below used Debug and completed successfully after the test repairs.
The combined engine suite includes the bridge responsiveness, repaired modern
shared-frame responsiveness, and combat-approach checks.

| Command | Result |
| --- | --- |
| `.\exodus.ps1 build -Configuration Debug` | PASS, existing compiler warnings |
| `.\tests\Test-ModernRuffleUiResponsiveness.ps1 -Configuration Debug` | PASS independently; trusted-frame response and untrusted-origin rejection |
| `.\tests\Test-RuffleEngine.ps1 -Configuration Debug` | PASS; final repaired shared-frame response 94 ms, below unchanged 750 ms limit |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration Debug` | PASS |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration Debug` | PASS; initialization reached 100% and deferred re-entry completed |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration Debug` | PASS |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug` | PASS |
| `.\tests\Test-FlashActivation.ps1 -Configuration Debug` | PASS |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot` | PASS; repository-controlled old-file loading and round-trip compatibility checks |
| `git diff --check` | PASS |

The WebView2 test reported that its isolated temporary profile remained locked
during bounded cleanup. Test assertions passed; no process was forcibly stopped
to remove the profile. The fixture lives in that isolated profile and is never
copied into the installed application resources. No existing Grimoire process,
runtime preferences, private bots, or account data were accessed for these checks.
Live authenticated combat, release profiling, and manual theme checks remain
outside this test-only milestone.

### Historical revalidation before P0.1

The following records the failures that motivated the repairs; these are not the
current official test results. Tests were run serially to avoid assembly-probe and
WebView profile collisions. Diagnostic probes used synthetic pages and isolated
profiles, without modifying existing Grimoire processes or runtime preferences.

| Command / configuration | Result and scope |
| --- | --- |
| `graphify reflect --if-stale`, graph queries, architecture report | Completed before source navigation |
| `.\exodus.ps1 build -Configuration Debug` | PASS, existing compiler warnings; runtime verification and dependency restore completed |
| `.\tests\Test-RuffleEngine.ps1 -Configuration Debug` | FAIL overall: modern shared-host test omits tooltip dependency and fails compilation; combat checked independently below because the combined script stops early |
| `.\tests\Test-ModernRuffleUiResponsiveness.ps1 -Configuration Debug` | FAIL independently: CS0246 for ModernTooltipPresenter, before any runtime probe |
| Isolated shared-host probe, missing dependency supplied | FAIL at runtime with original loopback fixture: no native response |
| Isolated shared-host probe, dependency + trusted fixture supplied | PASS 3/3: 103–130 ms response, unchanged production origin check; synthetic frame only |
| `.\tests\Test-RuffleBridgeResponsiveness.ps1 -Configuration Debug` | PASS independently: ordered burst delivery and UI yielding; not an animation benchmark |
| `.\tests\Test-RuffleCombatApproach.ps1 -Configuration Debug` | PASS independently: synthetic target approach semantics |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration Debug` | PASS: tokenized handshake and bidirectional relay |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration Debug` | PASS: reached 100%, session ready, deferred host re-entry; no authenticated crowd test |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot` | PASS; repository-controlled compatibility input only |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration Debug` | PASS: protocol, allowlist, viewport and shell source checks |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug` | PASS: client context, mutable state, load state and disposal isolation |
| `.\tests\Test-FlashActivation.ps1 -Configuration Debug` | PASS: default-engine activation baseline |
| `.\tests\Test-ModernTooltip.ps1 -Configuration Debug` | FAIL twice at owner-window activation prerequisite, before tooltip assertions; foreground graphical validation unavailable in this session, not evidence of a tooltip or Ruffle rendering defect |
| `git diff --check` | PASS; Git reports line-ending conversion notices for pre-existing working-tree files |

The ignored probe script `app/obj/ruffle-revalidation/Probe-SharedHost.ps1` compiles
the existing smoke and current host sources with the missing tooltip dependency.
It runs the original fixture, then changes only the fixture's top-level navigation
to a local virtual-host mapping at the production shell URL. It does not relax
IsTrustedDocument or change the production host. These are diagnostic variants,
not the official P0.1 repair described above. The script/profile
scratch is not part of the deliverable or release payload.

Release performance profiling, authenticated crowded combat, memory soak,
light/dark manual UI review, and installer/release-equivalent validation were not
performed. No runtime code, settings contract, installer, or release payload was
changed. Historical passed checks in the original implementation plan should be
read alongside the dated milestone context, rather than treated as fresh results.

## 6. Presentation outline

1. **Goal:** visible players + skill effects, smoother than Flash at parity.
2. **Architecture:** Ruffle runs behind WebView2, a synchronous compatibility
   bridge, and a local asset/socket adapter.
3. **Evidence today:** repaired tests, synchronized readiness/caps, and opt-in
   stage/bridge/queue diagnostics. Animation superiority remains unmeasured.
4. **Likely host costs:** frequent boundary crossings, pumping waits, callback
   handler time, allocation spikes. Measure before ranking their impact.
5. **Engine costs:** AVM2 scripts versus renderer/filter/overdraw/GC. GPU use alone
   does not identify the bottleneck.
6. **Implemented milestones:** smoke repairs, readiness/cap verification,
   bounded diagnostics, renderer choices, scoped hot-state reads and ordered
   notification batching. Collect controlled parity benchmarks.
7. **Next experiments:** measure direct/batched and renderer controls, then
   prioritize async UI, shared-shell admission or asset/background work using traces.
8. **Success gate:** improved p95/p99 at equal visuals and correct gameplay,
   across a declared hardware/population envelope; upstream collaboration where
   the expensive work is outside Grimoire.
