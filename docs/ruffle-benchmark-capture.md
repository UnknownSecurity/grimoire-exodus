# Ruffle / Flash benchmark captures (P0.3)

Captures are **off by default**. Launch a fresh client with an explicit flag to
collect one bounded window from the first ready session that logs in. No bot is
started, no running instance is controlled, and no visibility, animation, quality
or FPS setting is changed by capture. The opt-in probe adds timing work, so use
the same instrumented build and capture settings for both engines.

## Run a comparable pair

1. Build Release with `.\exodus.ps1 build -Configuration Release`. Select the engine
   in Settings before creating the client you will measure. Confirm the engine
   badge: a fallback to Flash is recorded as Flash, not Ruffle.
2. For both engines use the same game version, viewport, DPI, quality, effective
   stage cap, scene, player/cosmetic/effect load, and bot/packet-capture settings.
   Keep other clients and shell interactions consistent. Leave **Hide Players,
   Disable Animations and Lag Killer off**, and leave the game's own skill
   animations on. The diagnostics observe those conditions; they do not enforce
   them or modify player preferences.
3. Launch a new instance explicitly, log in, and enter the chosen scene during
   warmup. For example, from the repository root:

   ```powershell
   & '.\app\bin\Release\Grimoire Exodus.exe' --new-instance --no-plugins --performance-capture --performance-warmup-seconds=60 --performance-duration-seconds=120 --performance-scenario=crowded
   ```

   `--no-plugins` is optional; keep the choice identical across the pair. Warmup
   accepts 0–600 seconds (default 60); measurement accepts 5–600 seconds (default
   120). Scenario labels are restricted to `solo`, `moderate`, `crowded`, and
   `synthetic`; do not put a room name in a label. Without the capture flag these
   options do nothing. Timing starts after warmup on the owning UI thread, so a
   stalled message loop may delay the requested start/end; actual duration is
   recorded. A launch permits one attempt and never switches to another client.
4. Perform the same activity with all players visible and overlapping skill
   animations. Keep the measured client foreground and the window size stable.
   Let the timed window finish. Closing/disconnecting the captured session saves
   a partial report; ending before measurement saves a cancelled-window report.
5. Reports are written atomically through `AppPaths.PerformanceReportsDirectory`
   (`Performance Reports` in writable application data). Only the newest 20 files
   matching the application's generated report-name format are retained. Other
   files in that directory are preserved. Capture settings are not persisted.
6. Repeat at least three runs per engine, alternating order. Separate cold asset
   loading from warm steady combat. Start with one visible client, then repeat
   with a controlled background-client workload. Record any variation in avatars,
   equipment, effects and scene activity outside the report without identifying
   accounts or rooms. Equal avatar counts alone do not establish equal workloads.

## Report contents and interpretation

The report is aggregate JSON with schema version 1. It contains fixed metric
names, counters, sums, extrema and fixed histogram buckets; it does not retain
per-frame samples, arbitrary function names, arguments, packet bodies, URLs,
account/session labels, bot filenames, process IDs, heap data or browser profiles.
Unknown probe properties are discarded. Late batches from another capture
generation are rejected. Collection does not enter the legacy GBot JSON contract.

| Data | Scope / meaning |
| --- | --- |
| `StageUpdateIntervalMs` | Same opt-in ActionScript ENTER_FRAME probe on both engines; **update cadence, not presented frames or GPU duration** |
| `StageFramesOverBudget` | Sum of intervals longer than the then-current stage cap's interval plus 1 ms for getTimer quantization |
| `StageStallsOver100Ms` | Sum of update intervals over 100 ms |
| `BrowserRafIntervalMs` | Ruffle-page requestAnimationFrame scheduling only; cannot prove that a new SWF frame was rendered |
| Bridge metrics | Public bridge-call duration including transport serialization/result conversion, UI dispatch wait, engine UI execution time, fixed read/command/other categories, errors/timeouts/re-entry rejections |
| Diagnostic calls | Capture-control calls are counted separately by category; their duration remains in bridge totals |
| Bridge character counters | Serialized XML/JSON UTF-16 code units, not network bytes or equivalent logical payload sizes across engines |
| Host callback metrics | Host dispatch time and character volume; Ruffle queue wait, handler duration, rejection count, observed depth and retained-character peaks |
| Callback queue age | Maximum **observed** age at sampling/enqueue/dequeue, not an exact continuous maximum; entries queued before capture have no capture timestamp and are flagged by `CallbackUntimedHeadSamples` |
| Shell metrics | Shared shell request queue/handler timing and state-build size/time during this window; includes other clients' shell actions |
| Assets and sockets | Ruffle loopback adapter only: connection-admission wait, forwarded-request duration, completed-response bytes, failures and relayed TCP byte totals; no URLs or packet contents |
| CPU/memory/GC | Whole Grimoire process, plus associated WebView2 environment processes where available; browser totals may include shell and other clients |
| Host/browser CPU sums | Accumulated sampled CPU milliseconds; divide by actual elapsed milliseconds for CPU core equivalents, not percent of all machine cores |
| Memory | Private/working-set and approximate managed heap samples at 1 Hz; metric max is the peak **observed sample**, not a continuous peak or allocation total |
| Probe/scene metadata | Stage cap range, stage quality, constrained public game-version identifier, observed current-cell avatar count range (including self), visibility/animation/unknown-state flags |
| Surface metadata | Native game viewport min/max and starting DPI; Ruffle surface CSS size and device pixel ratio from browser samples |
| Build/workload metadata | Client assembly and bootstrap SHA-256, engine/host versions, client-count range, fixed scenario label and requested window settings |
| Ruffle diagnostic choices | Requested renderer/quality, recognized startup backend, observation source and explicit-request fallback; see the [P1.1 guide](ruffle-renderer-diagnostics.md) |
| P1.2 counters | Scoped snapshot fetch/served/fallback counts and scalar option transition/coalescing counts; [contract and interpretation](ruffle-hot-state.md) |

Metric units are included. Histograms have fixed upper bounds; p50/p95/p99 are
**bucket upper bounds**, not precise percentiles. A null upper bound means no
samples or the overflow bucket; inspect count and buckets. Counter totals use
`sum`; `count` is the number of observations. The same bucket table is numeric in
each metric's declared unit; byte/memory counters commonly overflow the duration-
oriented range, so use their sum/max rather than histogram percentiles.

The probe flushes approximately once per second and at stop. Browser rAF may omit
the final sub-second partial batch. Stage cadence uses millisecond timestamps;
this cannot resolve small differences in rendering latency. Whole-process sampling
and bridge/probe collection have observer overhead. The first sample of a browser
process establishes its CPU baseline; very short-lived processes or processes that
cannot be opened can be missed. Process sampling is limited to 64 associated IDs,
which are retained only in memory. Unsupported metrics on Flash (loopback assets,
Ruffle callback queue, browser rAF) are identified in metadata capabilities; zero
does not mean their underlying engine work costs nothing.
Browser process resource samples currently cover the Ruffle-associated environment;
Flash's modern-shell browser resources need an external process trace for a
whole-application resource comparison.

Use public bridge round-trip time for cross-engine comparison. Its execution
subphase covers the native control call on Flash and, since P1.4, script issue
through UI-side completion on Ruffle. Ruffle envelope serialization and response
decoding remain in total round-trip time; the execution subphases have different
boundaries. Ruffle's rAF
probe also adds one extra aggregate host call per second. Use an A/A run to assess
the collection overhead before attributing small differences to the engine.

## Validity gates before drawing a conclusion

- Require `completion: completed`, `stageSamplesPresent: true`, and comparable
  actual measurement durations. Cancelled/failed/zero-sample reports are diagnostics
  only. A file-export error is reported as a generic diagnostic, without payloads.
- Check the scene flags. Any unknown scene, animations-off, hidden world/avatar,
  or non-foreground sample disqualifies an animations-on, all-players-visible
  comparison. Avatar visibility observations cover the known world/avatar fields;
  inspect the live scene too, including ancestor visibility and in-game effect
  options that may differ between game versions.
- Match client and bootstrap hashes, public game version, stage cap/quality,
  client count, viewport and DPI.
  A viewport or cap range that changes during capture must be accounted for.
  Keep bots and packet capture consistent; their activity affects bridge rates.
- Require a recognized startup backend for Ruffle; a requested backend alone is
  insufficient. P1.1 records the pinned runtime's sanitized startup announcement.
  GPU adapter/acceleration, GPU time, compositor presentation, input-to-visible
  latency and cold/warm cache provenance remain **unmeasured**. Use an opt-in local
  profiler trace for those questions before a performance claim. Review raw
  traces locally because they can contain private data.
- Run an A/A control and compare repeated runs before A/B. Small changes inside
  one histogram bucket or below normal run variation are inconclusive. Do not
  describe these cadence measurements as “60 rendered FPS” or proof of no lag.

P0.3 provides the measurement infrastructure, not evidence that Ruffle already
outperforms Flash. The crowded authenticated comparison remains an operator-run
acceptance task; synthetic loading captures are deliberately not substitutes.

For a numeric side-by-side summary of two explicitly selected reports:

```powershell
.\tests\Compare-PerformanceCaptures.ps1 -FlashReport .\flash.json -RuffleReport .\ruffle.json | ConvertTo-Json -Depth 5
```

`ReportedConditionsMatch` checks the recorded conditions and metadata; it is not
proof of equivalent scenes or a performance winner. It does not export raw input
properties, labels or report paths. Use the reports' histogram ranges and a local
presentation trace for any claim of smooth animation.
For Ruffle-to-Ruffle renderer experiments use `-BaselineReport` and
`-CandidateReport`; the [P1.1 guide](ruffle-renderer-diagnostics.md) explains the
backend-evidence and equal-quality gates.
For notification batching experiments, use the same build with and without
`--ruffle-direct-notifications`. Compare outbound host-call rate, admitted-entry
rate, queue latency and stage cadence; see the [P1.3 contract](ruffle-notification-batching.md)
for bounds, failure semantics and counter definitions.
P1.4 also records internal async attempts, compatibility-wait duration and
invocation-queue depth. See [async UI operations](ruffle-async-ui.md) for the
migrated paths and cancellation/deadline rules. Compare UI responsiveness
alongside frame cadence; the two observations measure different costs.
P1.5 records shell admission rejection, expiry, abandoned work, retained
characters, scheduling yields and coalesced publications. Its shell queue peak
includes the active action; see [shared-shell scheduling](ruffle-shared-shell-scheduling.md).
P2.2 adds the callback scheduling mode/turn limits and foreground/background turn
and yield aggregates. Keep client activity, effective caps and window/workspace
state controlled; see the [background policy guide](ruffle-background-policy.md).

P2.3 records runtime version, source commit and archive pin, and checks renderer
announcements against the selected version. The separate
[runtime comparison guide](ruffle-runtime-comparison.md) covers pinned candidate
outputs and synthetic animation reports; those reports are not normal gameplay
captures and use their own schema/comparer. The default runtime remains 0.7.1.

P3 adds test-only [animation-fixture stack and timeline profiling](ruffle-bottleneck-profile.md).
It separates Ruffle Rust arena collection from browser V8 and native CLR GC;
the existing host `gc0/gc1/gc2` fields count CLR collections only. Diagnostic
ablations and profiled runs are excluded from the P2 equivalent-scene comparer.

P2.1 adds asset transport/cache mode, first-body-byte timing and cache/partial-byte
aggregates. Use the same build with and without `--ruffle-public-asset-cache`;
the [streaming/cache guide](ruffle-asset-streaming.md) explains eligibility,
freshness, quota boundaries and why initial bootstrap loading is outside the
automatic post-login capture window.
