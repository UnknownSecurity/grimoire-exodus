# P2.3: pinned runtime comparison and animation fixture

**Decision: retain Ruffle 0.7.1 as the production pin.** The 0.8.0 candidate ran
the synthetic animation fixture and produced matching frozen previews, but the
repeated cadence measurements did not establish an improvement. This milestone
adds reproducible comparison tooling; it does not promote a runtime or claim
that Ruffle now outperforms Flash in AQW.

## Candidate and integrity contract

The candidate is the official `@ruffle-rs/ruffle` 0.8.0 package, commit
`cd4cb8f45f144d5a9209f496ee09b60ad136b5b3`. Its release includes a move from
Webpack to esbuild and changes to shape tessellation; these are reasons to test,
not evidence of a performance win in Grimoire. [Official 0.8.0 release](https://github.com/ruffle-rs/ruffle/releases/tag/v0.8.0)

`app/Runtime/RufflePackages.json` is the checked-in catalog. It records both
versions, source commits, exact official npm archive URLs, archive SHA-256 pins,
every allowlisted JS/WASM file hash, and both license hashes. Candidate archive
SHA-256 is `33E36DB218A69723BF9263CCADDCABF2A8CF59D4634E28FA89A60D6969357363`.
The initial download also matched npm's published SHA-512 integrity value.
The license files have the same hashes in both packages.

The build reads the default package from this catalog; the same catalog is
embedded in the native client. Normal builds still download/copy 0.7.1. The
client verifies every selected runtime file, and the local adapter serves only
that selected package's filenames. Unknown experiment selections fail closed.
There is no arbitrary runtime path, package URL, user preference or nightly
auto-update option.

The process-scoped `GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT=0.8.0` selects only the
approved candidate. Selection is captured once per process. It must be used with
an isolated output containing that candidate's verified files; setting it on a
normal installation does not install a runtime and can make Ruffle unavailable.
Do not persist it in a user/machine environment or shell profile.

`Initialize-RuffleRuntimeExperiment.ps1` accepts a fresh destination beneath
`app/obj`, refuses existing destinations/links, copies an isolated baseline build,
then installs only archive/member-hash-verified candidate files and licenses. The
native integration executable stays byte-identical. It never modifies a running
installation or the canonical `app/Runtime/Ruffle` payload.

Renderer startup observations now require the exact selected pinned version;
candidate messages cannot masquerade as baseline observations. Captures include
the selected runtime version, commit and archive hash. Existing capture comparison
accepts the known candidate's version-matched renderer observation while retaining
its normal parity gates. Runtime-pair synthetic reports use the separate strict
animation comparison utility.

## Fixture and measured scope

`tests/fixtures/RuffleAnimationFixture.as` contains generated vector avatars and
skill-like rings, masks, glow/blur filters, alpha and additive blending. It uses
no AE assets, account data, room names or network requests. Counts are bounded to
100 avatars/200 effects; the measured scene used **48 avatars and 96 effects**.
Players remain visible and animations run. The cap is acknowledged at 60 and
quality is high. Renderer is explicitly requested/observed as `wgpu-webgl` for
both Ruffle versions. All captures use the same fixture and native binary.

The test runs the production bridge/local adapter in an offscreen native test
window, not the user's application. It warms up, freezes phase 30 for a preview,
then starts a fresh measurement window. Frame intervals use a fixed 1002-bin
millisecond histogram; no unbounded frame list or per-frame bridge polling is
added. Saturated/invalid histograms cannot pass the comparison gate. One Ruffle
instance runs per capture. Browser CPU covers its associated process-ID snapshot;
missing snapshot samples reject comparison. Reports do not export process IDs.
CPU/GC/private-byte end samples are taken before building/hashing the report;
the sampling boundary still includes the final bridge response and sampling work.

These are **ENTER_FRAME update intervals**, not presentation/GPU frame times.
Ruffle can deliver catch-up updates with 0–1 ms intervals, so a low median does
not mean extremely high rendered FPS. CPU per update also depends on how many
updates execute and is not a measure of visual work per presented frame. The
offscreen fixture and a single frozen preview cannot validate real skill-effect
fidelity, input latency, authenticated combat, background gameplay or soak.

## Results recorded for this milestone

Capture order was `A1 B1 B2 A2 A3 B3 B4 A4 F1 F2 F3`: A is 0.7.1, B is 0.8.0,
F is Flash.ocx. The native integration used the Debug configuration; upstream
JS/WASM packages are their published builds. Each fresh-process capture used five seconds of warmup and ten
seconds of sampling, with the same 944×581 client viewport in a 960×620 window.
The fixture SWF SHA-256 was
`EBE6755379ABB6AD095394BEF919EC26BA255F866BA8A3355024BFEB5FB18048`.

| Engine/runtime | Runs | Median run p95 interval (ms) | Median run p99 interval (ms) | Run p99 range (ms) | Median updates/second |
| --- | --- | --- | --- | --- | --- |
| Ruffle 0.7.1 | 4 | 149.5 | 164 | 119–191 | 35.21 |
| Ruffle 0.8.0 | 4 | 208.5 | 234 | 203–248 | 26.01 |
| Pinned Flash.ocx | 3 | 31 | 43 | 32–44 | 59.09 |

Candidate median run p99 was 42.7% higher in the final recorded batch. Absolute
timings also differed appreciably in exploratory captures: this is a small,
variable local experiment rather than a statistically established general
regression. It provides no consistent candidate win on which to base promotion.
Median browser CPU ms/update was 35.03 for baseline and 37.79 for candidate;
the candidate also executed fewer updates.
Flash runs in the native host, so its browser CPU field is zero by construction
and must not be compared as a total-process CPU saving.

Frozen baseline/candidate previews were visually inspected and their PNG bytes
matched at the captured phase. This is useful synthetic parity evidence, not
full animation/game fidelity certification. Raw reports, previews and the
sanitized comparison are under ignored `app/obj/p23/final-trials` and
`app/obj/p23/final-animation-comparison.json` for this local run; they are not release
payloads or committed machine-specific benchmark data.

## Reproduce an isolated comparison

Run PowerShell from the repository root. The normal build may download pinned
dependencies; the animation fixture needs the hash-checked Flex/Flash Player
toolchain described in `game-client/README.md`.

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory app/obj/runtime-review/base
.\tests\Initialize-RuffleRuntimeExperiment.ps1 `
  -BaselineOutputDirectory app/obj/runtime-review/base `
  -OutputDirectory app/obj/runtime-review/candidate -Version 0.8.0
.\game-client\Build-DesktopSwf.ps1 `
  -EntryPoint tests/fixtures/RuffleAnimationFixture.as `
  -OutputPath app/obj/runtime-review/animation.swf

$env:GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT = $null
.\tests\Test-RuffleAnimation.ps1 -OutputDirectory app/obj/runtime-review/base `
  -SwfPath app/obj/runtime-review/animation.swf `
  -ReportPath app/obj/runtime-review/results/A1.json

$previousExperiment = $env:GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT
try {
  $env:GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT = '0.8.0'
  .\tests\Test-RuffleAnimation.ps1 -OutputDirectory app/obj/runtime-review/candidate `
    -SwfPath app/obj/runtime-review/animation.swf `
    -ReportPath app/obj/runtime-review/results/B1.json
} finally { $env:GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT = $previousExperiment }

.\tests\Test-RuffleAnimation.ps1 -OutputDirectory app/obj/runtime-review/base `
  -SwfPath app/obj/runtime-review/animation.swf -Engine FlashActiveX `
  -ReportPath app/obj/runtime-review/results/F1.json
```

Repeat independent processes with distinct report names, interleaving runtime
order. Collect at least three runs for each included runtime. Preserve existing
experiment/report directories: choose a new destination for another experiment.
Compare explicit reports, for example after collecting the corresponding runs:

```powershell
$reports = @('A1','A2','A3','B1','B2','B3','F1','F2','F3') | ForEach-Object {
  "app/obj/runtime-review/results/$_.json"
}
.\tests\Compare-RuffleRuntimeAnimations.ps1 -Reports $reports
```

The comparer checks build/harness/fixture identity, source-pinned package
identity, viewport, browser/backend, scene flags/counts/cap/quality, histogram
counts/percentiles, CPU sample completeness and capture windows. It exports only
allowlisted aggregates, rejects duplicate report paths and never recommends
automatic promotion. It cannot prove that hand-edited reports came from
independent real executions.

## Production and promotion boundary

P3's separate [bottleneck profile](ruffle-bottleneck-profile.md) adds test-only
stack sampling, browser trace aggregates and counterfactual scene modes. The
normal comparer rejects these instrumented/ablated reports, preserving this
milestone's equivalent-scene comparison gate. Host `gc0/gc1/gc2` counts refer to
CLR collections, not Ruffle's Rust arena or browser V8 collection.

Default engine/Flash fallback, legacy GBot serialization/commands and the shipped
bootstrap SWF retain their existing paths. Production build/staging, client
update validation and updater required-file lists remain synchronized with 0.7.1;
`Test-RuffleRuntimeCatalog.ps1` checks that contract. Candidate package filenames
are deliberately not accepted as a production portable update payload.

A future promotion needs repeated real crowded-room captures with players and
skills on, visual/interaction parity, loading/reconnect and multi-client soak,
plus the full compatibility suite. Then change the default catalog entry and
coordinate build assertions, staging, update/updater requirements, tests,
licenses and runtime-facing documentation in the same change. Do not replace
individual JS/WASM files in place or promote solely from a release note.

## Compatibility checks completed

Native verification used isolated outputs: `app/obj/p23/check-debug` and
`app/obj/p23/check-release` for the default package, with byte-identical native
clones at `check-candidate` and `check-release-candidate` for the candidate.
Candidate processes used the experiment environment variable; default-package
and Flash checks cleared it. No running Grimoire process was stopped or modified.
Later combined-tree Debug/Release builds at `app/obj/p23/latest-Debug` and
`latest-Release` also rechecked repository-controlled legacy GBot compatibility
after concurrent unrelated native source saves.

| Check | Result |
| --- | --- |
| `.\exodus.ps1 build -Configuration Debug -OutputDirectory app/obj/p23/check-debug` | Pass |
| `.\exodus.ps1 build -Configuration Release -OutputDirectory app/obj/p23/check-release` | Pass |
| `Test-RuffleRuntimeCatalog.ps1` | Pass; default build/staging/update/updater requirements stay synchronized |
| `Test-RuffleAnimationComparison.ps1` | Pass; rejects changed scenes/pins/builds, incomplete CPU samples, invalid/fractional/saturated histograms, empty scenes and mismatched clocks |
| `Test-PerformanceCaptureComparison.ps1` | Pass; includes candidate version matching and wrong-version rejection |
| `Test-RuffleEngine.ps1` | Debug/Release, default/candidate pass; includes existing engine milestones, catalog checks and animation comparison gates |
| `Test-RuffleLoadProgress.ps1` | Debug/Release, default/candidate pass; real readiness/caps/callbacks/counters |
| `Test-RuffleSocketProxy.ps1` | Debug/Release, default/candidate pass |
| `Test-ClientSessionIsolation.ps1` | Debug/Release, default/candidate pass |
| `Test-MultiClientBotIsolation.ps1` | Debug/Release, default/candidate pass |
| `Test-ModernUiProtocol.ps1` | Debug/Release, default/candidate pass |
| `Test-HotStateBridge.ps1` | Debug/Release, default/candidate pass on Flash and Ruffle |
| `Test-FlashActivation.ps1` | Debug/Release, default/candidate pass |
| `Test-LegacyGbotCompatibility.ps1 -BotDirectory .\app\Bot` | Debug/Release, default/candidate loading and round trips pass |
| `Test-FlashLoadProgress.ps1` | Debug/Release pass |
| `Test-UpdateService.ps1`, `Test-StartupDiagnostics.ps1`, `Test-UpdaterMerge.ps1` | Release pass |
| `.\exodus.ps1 installer` | Packaging pass; existing ICE fallback required |
| `npm --prefix desktop-ui test` | 26 tests pass, including exact selected-version renderer observations |
| `git diff --check` | Pass |

Test scripts are under `tests/`. Native test invocations used
`-Configuration <Debug|Release> -OutputDirectory <matching isolated output>`.
`Test-RuffleRuntimeCatalog`, `Test-RuffleAnimationComparison` and
`Test-PerformanceCaptureComparison` do not take those configuration/output
arguments. Animation captures used `Test-RuffleAnimation.ps1` with the arguments
and order documented above. The shipped bootstrap SWF and unrelated source/UI
work were preserved. No frontend production bundle rebuild was needed for P2.3.

The first baseline shared-host smoke and its isolated retry failed a 600 ms
post-peer-disposal progress assertion. Investigation found the synthetic harness
left its survivor inactive when it closed the selected frame. Production
`ClientSessionManager.Remove` selects the survivor first. The fixture now models
that same selection transition before disposing the peer; its original 600 ms
window and frame/timer/echo assertions are unchanged. Debug and Release pass for
both packages after that fixture correction.

WiX ICE validation returned exit code 204; its existing link retry with ICE
validation suppressed produced the installer. ICE validation itself was
unavailable. Some shared-host runs warned that their isolated synthetic browser
profile remained busy during bounded cleanup; functional checks passed and no
process was forcibly stopped. Full authenticated gameplay, on-screen GPU/
presentation profiling, alternate renderer/MVP paths and prolonged soak remain
promotion work.
