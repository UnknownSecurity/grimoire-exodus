# Ruffle renderer and quality diagnostics (P1.1)

These web-renderer diagnostics are retained for baseline comparisons. The application now selects the [native Ruffle adapter](native-ruffle-runtime.md).

Use **Settings → Performance → Ruffle renderer / Ruffle quality** in either
interface. Both default to **Automatic**. Save, then create a new Ruffle client.
Each client retains an immutable snapshot of its load choices. Saving these choices does not
restart existing clients, change their quality, start a bot, or alter animation,
visibility or frame-rate settings. Flash's rendering profile and render quality
remain separate preferences. The Ruffle controls are disabled while Flash is the
selected engine; their saved values are retained.

| Renderer choice | Requested backend in capture | Use |
| --- | --- | --- |
| Automatic | `automatic` | Omit the override; retain the pinned runtime's selection order |
| WGPU / WebGL | `wgpu-webgl` | Request Ruffle's WGPU renderer over WebGL |
| WebGL | `webgl` | Compare the separate WebGL backend |
| Canvas | `canvas` | Compatibility/diagnostic comparison; verify effect fidelity |
| WebGPU (experimental) | `webgpu` | Request WebGPU where available; verify the selected backend |

Quality choices are Automatic, High, Medium, Low and Best. Automatic omits the
override; other choices pass the corresponding lowercase `quality` value at
load. The game can subsequently change stage quality. A quality request is not
proof of antialiasing level, equal visual fidelity or lower GPU cost. In the
pinned source, Canvas and WebGL do not implement dynamic `set_quality` changes.
Inspect the scene and observed stage quality, and separate reduced-quality
experiments from equal-quality comparisons. [Pinned Canvas implementation](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/render/canvas/src/lib.rs#L510),
[pinned WebGL implementation](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/render/webgl/src/lib.rs#L1113).

Explicit High and Best also render compact viewports closer to the bootstrap's
960×550 native movie size before browser downsampling. This respects device DPI,
preserves the visible viewport and input coordinates, and updates only on resize.
Extra raster scale is capped at 2× per dimension and two native movie areas in
physical pixels; an already larger surface is never reduced. Enlarging the
window removes the extra scaling when native pixel coverage is sufficient.
Automatic, Medium and Low retain their original surface sizing. This reduces
small-vector aliasing at an additional GPU cost; it cannot restore detail absent
from bitmap assets or guarantee a crowded-room frame rate.

`tests/Test-RuffleCompactRendering.ps1 -Configuration Debug` checks the production
host with a synthetic text/vector SWF, a 640×360 content surface and a 960×620
window. It verifies pointer coordinates, bounded raster size, resize restoration,
and light/dark previews saved under `app/obj/compact-rendering`. It does not open
the application or access accounts.

Only allowlisted choices enter the host page. Missing or unsupported saved values
load as Automatic; invalid choices submitted through Settings are rejected before
preferences are saved. These fields belong to application preferences, outside
the legacy GBot serialization contract.

## Requested versus observed

Ruffle 0.7.1 supports `preferredRenderer` and `quality` as load options. Its backend
builder moves the preferred backend to the front of the normal list and tries
remaining backends when initialization fails. This can result in a different
backend from the request. No automatic preference rewrite or game reload is
introduced here. [Load-options API](https://ruffle.rs/js-docs/master/interfaces/Config.BaseLoadOptions.html),
[pinned backend selection](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/web/src/builder.rs#L479).

The public Player API does not expose a selected-renderer getter. The pinned web
bundle emits one startup announcement using its native `renderer_name()`. A
page-local adapter temporarily observes that exact 0.7.1 announcement and forwards
only a backend from the four-value allowlist. It preserves console forwarding and
restores the original logger after observation or load completion. It never
collects arbitrary console contents, panic reports, adapter names or device IDs.
The native receiver independently validates the bounded, versioned observation.
This is a version-specific adapter, not a stable upstream diagnostic API.
[Public Player API](https://ruffle.rs/js-docs/master/interfaces/Player.PlayerV1.html),
[pinned native renderer name](https://github.com/ruffle-rs/ruffle/blob/89a7049965f3090e706265670df309a5128233ac/web/src/lib.rs#L350).

The [P0.3 capture workflow](ruffle-benchmark-capture.md) now records:

| Field | Meaning |
| --- | --- |
| `metadata.requestedRenderer` / `requestedQuality` | Immutable choices for this client, including `automatic` |
| `metadata.selectedRenderer` | Recognized backend at startup; null when unavailable |
| `metadata.rendererVerification` | `ruffle-0.7.1-startup-announcement`, or an explicit unavailable/not-applicable state |
| `metadata.rendererFallback` | True/false for a recognized explicit renderer request; null for Automatic, unknown observation or Flash |
| `observedStageQualities` | Stage-quality values observed by the shared ActionScript probe during the window |

The startup observation does not establish hardware acceleration, adapter choice,
GPU time, composited FPS, or later device-recovery behavior. If the announcement
changes or is absent, the report retains an unknown backend; it never substitutes
the requested backend. Use an opt-in local presentation/GPU trace for those
questions. Raw profiler traces can contain private data and should be reviewed
locally.

## Compare a renderer pair

Use the same Release build, interface/host, WebView2 version, scene, viewport,
stage cap and observed quality. Keep players visible and animations enabled.
Change one option, create a new client, warm up, capture, and repeat in alternating
order. The same machine supporting WebGPU in one run does not establish its
availability elsewhere. Inspect fallback before interpreting results.

```powershell
.\tests\Compare-PerformanceCaptures.ps1 -BaselineReport .\ruffle-auto.json -CandidateReport .\ruffle-webgpu.json | ConvertTo-Json -Depth 5
```

The existing `-FlashReport` / `-RuffleReport` invocation still compares engines.
The Ruffle-pair mode also checks equal host/runtime versions and requires a
recognized startup backend in both reports. It permits the renderer choice to
differ, but requires equal observed stage quality for its conditions-match flag.
A reduced-quality experiment may still produce useful numeric summaries while
failing that equal-quality gate. Neither mode declares a performance winner or
proves equivalent scene activity. Older P0.3 reports without a backend observation
are diagnostic summaries and fail this new backend-evidence gate.

Synthetic validation covers Automatic, Canvas/High, WebGPU/Best, WebGL/Low and
WGPU-WebGL/Medium load choices, plus an isolated WebGPU-unavailable fallback.
These probes load the official login screen without account credentials. They
verify configuration, readiness and counter flow; authenticated crowd/effect
fidelity, a complete driver matrix and measured performance improvement remain
operator-run acceptance checks. See the [validation record](ruffle-performance-review.md#p11-implementation-and-validation).
