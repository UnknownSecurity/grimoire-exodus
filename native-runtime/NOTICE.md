# Native Ruffle attribution and source

The native engine is built from **GrimCodex Ruffle**, by zsxbb and its
contributors, and **Ruffle**, by the Ruffle contributors. Original copyright,
license notices and source provenance are retained. This integration does not
claim authorship of either project. The Exodus product branding, menu design,
host theme integration and local runtime changes are maintained in Exodus.

The windowing dependency is winit 0.30.13, by the winit contributors, licensed
under MIT/Apache-2.0. Its crates.io archive is SHA-256 pinned in the build script.
The local Windows-only change permits a separate event loop on each dedicated
engine thread, including replacement sessions after an earlier session closes.
The original guard remains active on other operating systems. Lifecycle and
concurrent-session tests exercise this integration; it is not an upstream
Ruffle or winit DLL API guarantee.

- GrimCodex Ruffle: https://github.com/zsxbb/grimcodex-ruffle
- Exact corresponding source: https://github.com/zsxbb/grimcodex-ruffle/tree/5ded8116bafc31b5a99910ac8c49619f01a913fd/engine
- Ruffle: https://github.com/ruffle-rs/ruffle
- Local modifications: `exodus-runtime.patch`, shipped beside the DLL.
- Reproduction: `native-runtime/Build-NativeRuntime.ps1` in the Exodus source.

The modified native engine is licensed under GPL-3.0. Its upstream Ruffle
components retain their MIT/Apache-2.0 notices. Distributions containing the
linked native integration must comply with GPL-3.0 for the combined work;
pre-existing CC0 source retains its original dedication. No original copyright
or license grant is removed by this notice. Keep these notices and corresponding
source available when redistributing a build. Downloaded binaries and toolchains
are not source files and are not checked into this repository.

The adapter adds a versioned C ABI, supplies the existing Grimoire Ruffle
bootstrap parameter, and routes engine settings, shared objects, and bounded
crash diagnostics into the host's writable data directory. Normal engine trace
file logging is disabled. The engine does not replace the CLR host's Windows
unhandled-exception filter. The host manages window embedding, lifecycle, and
legacy command compatibility.

ABI 2 adds expiring queued requests and engine health reporting. Embedded builds
use Rust unwinding with a per-session panic boundary, retain host callbacks until
the native thread joins, and initialize shared drawing settings once. Fault
injection is a separate test-only feature and is excluded from application
packages. These changes contain recoverable engine panics; they do not promise
isolation from a native memory fault or a graphics driver failure.

GPU errors and maintenance schedules are scoped to their device/window. Failed
uploads return arena reservations; large upload bursts and explicit cleanup
release retained staging buffers. Globals-buffer allocation is checked before
mapping, retries after idle resources are released, and caches only valid data.
Test-only regressions exercise upload failure, allocation retry, and device loss
without affecting another native client.

Completed GPU work waits in a bounded background-cleanup queue. Overflow is
released on the producing thread outside the sender lock, retaining the existing
inline-release behavior and preventing an unlimited cleanup backlog under load.

User-facing titles, native menus, prompts, icons and product metadata use Exodus
branding. Existing native settings are copied to the new names without replacing
a destination or removing the old file. Upstream source/module names and legacy
ABI identifiers remain where needed for provenance or compatibility; they are
not presented as Exodus-authored upstream work.
