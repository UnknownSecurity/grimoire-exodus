# P3: animation-fixture bottleneck profile

P3 adds repeatable, test-only profiling of the existing synthetic avatar/skill
fixture. The first controlled matrix points to rendering and filter-related
work as the leading investigation for this scene. It does not establish the
bottleneck of authenticated AQW combat or demonstrate an improvement over Flash.
The production runtime remains 0.7.1, and the shipped game bridge is unchanged.

## Method and attribution

`Test-RuffleAnimation.ps1` now accepts `-ProfileKind none|timing|cdp` and
`-ProfileMode`. Defaults retain the full animated scene without profiling. Each
capture creates its own native fixture and browser environment. No running
Grimoire instance, saved preference, game session or bot is changed.

The CDP path uses WebView2's in-process protocol API; it opens no debugger port.
It samples the page's main thread at a requested 2 ms interval, records a bounded
browser timeline, and reads numeric browser heap counters. The shipped, pinned
Wasm already contains a function-name section, so matching Rust symbols can be
resolved without changing the runtime or making a custom engine build.
[Microsoft's WebView2 CDP API](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/chromium-devtools-protocol)

The trace requests an 8 MiB buffer and retains at most 250,000 events for
aggregation; CPU profiles are capped at 60,000 samples and 100,000 nodes. A
truncated/lost trace fails the matrix summary rather than appearing as low cost.

Every CPU sample belongs to one category, using its nearest recognized semantic
stack frame. Generic Rust helpers can inherit AVM2/render/collector attribution
from their callers. Rendering includes display-list traversal, wgpu/glow and
recognized WebGL calls. Unknown work stays explicitly unattributed. The time
estimate is profile duration multiplied by sample share, following DevTools'
hit-count approach. Signed timestamp deltas are reconstructed and paired samples
sorted; observed out-of-order samples are counted rather than silently clamped.
[DevTools CPU profile model](https://github.com/ChromeDevTools/devtools-frontend/blob/main/front_end/models/cpu_profile/CPUProfileDataModel.ts)

These are estimates of main-thread stack residency, including possible native
driver waits. They are not exclusive processor utilization or hardware GPU time.
Inlining and sampling can miss short calls. Browser trace durations are inclusive
and can overlap across nested events and threads; never add them to the sampled
stack totals. A missing GPU event means unmeasured GPU work, not zero GPU cost.

The three collection domains remain separate:

| Domain | Measurement | Limit |
| --- | --- | --- |
| Ruffle Rust arena | Pinned `gc_arena` collect/trace/mark/sweep stacks | Sampled collection residency, not exact pause distributions or live heap |
| Browser V8 | `(garbage collector)` samples and allowlisted V8 GC trace events | Includes browser JavaScript; not the Rust arena |
| Native CLR | Existing host `gc0/gc1/gc2` counters | .NET host collections only |

Browser `Runtime.getHeapUsage` fields also do not measure Ruffle's Rust live heap.
The matching upstream player performs arena collection debt work in its update
path; changing the CLR collector would not tune that code.
[Pinned player update implementation](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/core/src/player.rs)

## Diagnostic scenes

All variants use the same fixture bytes, build, runtime and initial scene counts.
Select one mode per fresh capture; mode changes are not a reversible interactive
settings interface.

| Mode | Difference from `full` | Interpretation |
| --- | --- | --- |
| `full` | Visible animated avatars and skills, filters/masks/blends enabled | Baseline |
| `script-only` | Hides actors/effects; retains transform-update loop | Removes visible rendering work; not a proposed player-hiding optimization |
| `static-render` | Fixed phase; skips per-frame transform writes | Removes script writes **and** invalidation; not a pure AVM2 comparison |
| `no-filters` | Removes Glow/Blur filters | Diagnoses filter-related work with a changed image |
| `no-masks` | Clears masks and hides their mask shapes | Diagnoses mask-related work with a changed image |
| `normal-blend` | Replaces additive blending with normal blending | Diagnoses blend work with a changed image |
| `allocation-pressure` | Adds bounded temporary object/array batches | Positive control for AVM2/allocation/collection attribution |

Allocation stress accepts 1–512 top-level objects per update and retains only a
16-batch ring. Each object also owns a small payload array; the object counter is
not a byte-allocation measurement. Other modes allocate no stress batches.
Timing/CDP modes record coarse integer-millisecond handler work, including
property setters and optional stress allocation. That timer excludes the rest of
the engine frame and cannot measure all AVM2 work.

## Observations from the controlled matrix

The CDP matrix has three fresh-process runs per mode, reversing order in the
middle round: 4 seconds warmup, 6 seconds measurement, 48 avatars/96 skills,
944×581 content viewport, high quality, requested cap 60, Ruffle 0.7.1 commit
`89a7049965f3090e706265670df309a5128233ac`, WebView2 159.0.4402.72, and verified
`wgpu-webgl`. All captures share the same native/fixture/harness identities.
The compiled fixture SHA-256 is
`2CD7173360223885AE6DD7B8EC8EE8A2104DF64D5103EDD90527C0A7E3B3013F`.
The native integration SHA-256 is
`DECDCE5A2E3E8A3CFA10F967A7F86228F17C8B1008CF340F93392E99E3695AD4`;
the combined harness/profiler source SHA-256 is
`501FEABC4CB8E0F5CAE0F92E13B160FCF9657FABF2BFCB235BFFB10CB85D6C1D`.

Numbers below are medians of three runs. Stack percentages exclude samples
classified idle. Percentages are independently computed medians, so columns
need not sum to 100. The remaining work includes explicitly unattributed stacks
and browser work.

| CDP mode | Updates/s | p95 / p99 update interval (ms) | Render stack % | AVM2 stack % | Rust collection % | Handler ms/update |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Full scene | 50.1 | 101 / 114 | 73.2 | 3.4 | 0 sampled | 0.224 |
| Script-only | 59.8 | 18 / 33 | 12.6 | 5.4 | 0 sampled | 0.399 |
| Static render | 59.7 | 33 / 43 | 52.7 | 0.6 | 0 sampled | 0.000 |
| No filters | 59.7 | 28 / 44 | 54.8 | 3.5 | 0 sampled | 0.492 |
| No masks | 38.5 | 137 / 143 | 73.2 | 3.9 | 0 sampled | 0.261 |
| Normal blend | 37.3 | 136 / 150 | 69.2 | 4.6 | 0 sampled | 0.307 |
| Allocation pressure, 256/update | 32.8 | 148 / 162 | 73.0 | 7.3 | 1.03 | 0.684 |

The full-scene captures resolved every encountered Wasm sample (zero unresolved
Wasm samples). The leading trusted leaf symbol in all three was
`<wgpu_hal::gles::Queue as wgpu_hal::dynamic::queue::DynQueue>::submit`.
Command-encoder `finish`, glow buffer binding, bind-group creation and allocation
helpers also appeared. These point to submission/state/driver work as candidates;
they do not prove which GPU operation was expensive. The selected trace categories
provided paint/script/V8 events but no allowlisted hardware-GPU timing signal.

Rendering is the strongest fixture lead: the update loop remains active in
script-only, and removing filters retains visible animated objects while
substantially improving cadence. Static-render also reduces invalidation work.
The no-mask and normal-blend cases did not establish a benefit, and were highly
variable; do not interpret their median regressions as a general cost ranking.
About 23% of full-scene non-idle samples remain unattributed, rising to about
82% for script-only. The attribution is partial rather than a complete engine
cost decomposition.

The ordinary full scene produced no sampled Rust collection frames. Under
allocation pressure, every run did: 6, 7 and 10 samples, with a median 1.03% of
non-idle samples. This is a useful positive control, not evidence that gameplay
GC is negligible. The stress workload's median top-level object count was 50,944
within the capture. V8 collection contributed a median 0.29% of full-scene
non-idle samples, independently of the Rust collector.

Instrumentation controls expose substantial run variability: full/none measured
41.2 updates/s and p99 142 ms; full/timing 40.1 and 152 ms; full/CDP 50.1 and
114 ms. The timer is coarse and profiling changes scheduling/workload. These
controls do not establish a stable profiler overhead or a precise optimization
percentage. Treat the ablations as diagnostic leads, and repeat equal-scene,
unprofiled tests for any eventual patch.

Six additional unprofiled captures corroborated the filter/visibility lead,
using the same frozen build/harness/fixture and three runs per mode:

| Unprofiled mode | Updates/s | p95 / p99 update interval (ms) | Browser CPU ms/update |
| --- | ---: | ---: | ---: |
| Full scene control | 41.2 | 128 / 142 | 29.56 |
| No filters | 59.8 | 32 / 45 | 16.84 |
| Script-only | 59.8 | 18 / 33 | 5.93 |

The full unprofiled control's individual cadence ranged from 40.8 to 48.4
updates/s; no-filters stayed between 59.6 and 59.9. These are changed-scene
comparisons, not a shipped performance improvement. In total, the matrix contains
33 Ruffle captures (21 CDP, 3 timing-only, 9 unprofiled). A separate default
Flash fixture capture also passed, validating the unchanged full-scene path;
one Flash run is insufficient for a new Flash/Ruffle performance comparison.

## Prioritized next investigations

1. **Render/filter path:** collect on-screen presentation/GPU evidence and
   instrument pass count, intermediate target size/reuse, bind-group/state churn
   and command submission at the matching upstream revision. Test reuse or
   invalidation improvements one at a time, preserving masks, blends, filtering
   and draw order. The upstream surface already chunks draws and handles stencil
   state, and its filter path already accepts a texture pool; first verify where
   those mechanisms miss reuse rather than adding a duplicate cache.
   [Pinned surface implementation](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/render/wgpu/src/surface.rs),
   [pinned filter implementation](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/render/wgpu/src/filters.rs)
2. **Separate submission from GPU execution:** the pinned web GL backend uses
   `AutoFinish` fence behavior. Investigate whether the hot submit stack contains
   driver waiting before proposing any synchronization change. Do not disable
   fences or validation from this CPU profile alone.
   [Pinned web backend setup](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/render/wgpu/src/backend.rs)
3. **AVM2 and allocation:** repeat with representative redistributable AE frame
   scripts and effect creation/destruction. This fixture's transform loop is too
   simple to justify VM opcode rewrites or a native-helper fork. Use the stress
   control to validate any collection instrumentation, then measure real
   allocation and retained-arena trends before changing collector policy.
4. **Acceptance:** an eventual patch needs equal-scene unprofiled Flash/Ruffle
   comparisons, visual checks for animated/frozen phases, bridge responsiveness,
   legacy GBot compatibility and multi-client soak. Filter removal, hiding
   players or lowering quality are not equivalent-scene optimization evidence.

## Reproduce

Build into an isolated output and compile the synthetic SWF once. The first build
can obtain hash-pinned runtime/tool dependencies. Keep ordinary application
workloads quiet during captures; do not close an existing client to do so.

```powershell
.\exodus.ps1 build -Configuration Release -OutputDirectory app/obj/p3/release
.\game-client\Build-DesktopSwf.ps1 -EntryPoint tests/fixtures/RuffleAnimationFixture.as -OutputPath app/obj/p3/animation.swf
.\tests\Test-RuffleAnimation.ps1 -Configuration Release -OutputDirectory app/obj/p3/release -SwfPath app/obj/p3/animation.swf -ReportPath app/obj/p3/full-cdp.json -Seconds 6 -WarmupSeconds 4 -ProfileMode full -ProfileKind cdp
```

Use fresh report paths; captures refuse to overwrite reports. For a controlled
matrix, repeat three times and reverse the order of the middle round. The matrix
used here includes `full/none`, `full/timing`, and `full/cdp` to expose
instrumentation effects, followed by each diagnostic mode with `cdp`. Use
`-AllocationObjects 256` for the stress case. Keep 48 avatars, 96 skills, high
quality, 60 Hz requested cap, viewport, browser version and all identity hashes
constant. Do not rebuild the native harness or SWF between captures.

```powershell
$reports = Get-ChildItem app/obj/p3/matrix -Filter *.json | Select-Object -ExpandProperty FullName
.\tests\Summarize-RuffleFixtureProfiles.ps1 -Reports $reports | ConvertTo-Json -Depth 8
```

The summarizer requires explicit distinct reports, verifies pinned identities
and matching capture conditions, and rejects truncated traces, missing process
CPU samples and lost/double-counted attribution hits. It exports fixed aggregates
only. The normal P2 runtime comparer rejects profiling and diagnostic scenes;
visually different ablations cannot count as an equivalent-scene performance win.

Capture output is local and ignored under `app/obj`. Raw trace events and raw CPU
profiles remain in memory. Reports contain aggregate metrics and up to 20 portable
symbols verified against the pinned binary; they omit URLs, trace arguments,
process/thread identifiers, browser profiles and arbitrary JavaScript names.

## Validation and limits

The profiling parser and summary have synthetic contract checks integrated into
`Test-RuffleEngine.ps1`: stack attribution, separate collector domains, malformed
profiles, signed/out-of-order timestamps, Wasm name parsing, pin checks, trace
limits and aggregate-only export. Default full-scene captures retain the P2
comparison path. Production Flash/bridge and legacy GBot contracts are unchanged.

Completed checks for this test/documentation milestone:

| Check | Result |
| --- | --- |
| `exodus.ps1 build -Configuration Debug -OutputDirectory app/obj/p3/debug` | Pass |
| `exodus.ps1 build -Configuration Release -OutputDirectory app/obj/p3/release` | Pass |
| `Test-RuffleEngine.ps1` | Debug/Release pass; includes profiling parser/summary, catalog, P2 comparer and existing engine milestone checks |
| `Test-RuffleLoadProgress.ps1`, `Test-FlashLoadProgress.ps1` | Debug/Release pass |
| `Test-RuffleSocketProxy.ps1`, `Test-ClientSessionIsolation.ps1`, `Test-MultiClientBotIsolation.ps1` | Debug/Release pass |
| `Test-ModernUiProtocol.ps1`, `Test-HotStateBridge.ps1`, `Test-FlashActivation.ps1` | Debug/Release pass |
| `Test-LegacyGbotCompatibility.ps1 -BotDirectory .\app\Bot` | Debug/Release loading and round trips pass |
| `Test-RuffleAnimation.ps1` | 33 controlled Ruffle captures and one default Flash capture pass |
| `Summarize-RuffleFixtureProfiles.ps1` | All 33 frozen Ruffle reports pass final controlled-matrix checks |
| `Test-RuffleFixtureProfileSummary.ps1` | Pass after final sidecar/module/allocation-budget checks |
| `git diff --check` | Pass |

Native test commands used `-Configuration <Debug|Release> -OutputDirectory
app/obj/p3/<debug|release>`. Pure catalog/comparison/summary contract scripts do
not take those arguments. Existing compiler warnings remain. No runtime pin,
production source, deployment payload or frontend bundle was changed, so an
installer build was not part of P3. The production bootstrap SWF hash remains
unchanged; only the synthetic fixture was rebuilt into ignored test output.

Unrelated source saves made during final review were preserved. Additional
Debug/Release builds at `app/obj/p3/final-debug` and `final-release` passed,
including fresh legacy GBot loading/round trips, profiling parser and modern UI
protocol checks. The measurements above deliberately remain tied to the earlier
frozen integration hash; they were not mixed with those newer application builds.

The fixture runs offscreen and has no game assets, networking, login, real player
scripts or packet pressure. ENTER_FRAME interval percentiles measure update
cadence, not presented FPS. A short sampled window cannot establish memory-leak
behavior. Full on-screen crowded-room captures with visible players and skill
animations, visual parity and repeated load/unload soak remain required before
an engine patch or adoption claim.
