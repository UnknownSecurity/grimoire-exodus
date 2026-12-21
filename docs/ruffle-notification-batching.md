# P1.3: bounded Ruffle notification batches

Ruffle now groups no-return notifications before crossing into the native host.
A synthetic burst of 100 notifications uses four admissions, with the same
notification order. This reduces crossings; it does not establish a crowded-room
frame-time improvement. Flash ActiveX and the legacy GBot serialization contract
retain their existing paths.

## Transport and ordering

`app/Resources/Ruffle/index.html` negotiates protocol 1 with the document's
existing scoped host object. `RuffleFlashBridge` accepts each batch synchronously
and acknowledges its final sequence number. Handler execution remains deferred
on the owning UI thread, through the existing FIFO. Both standalone WebView2 and
the modern shell's trusted child frame use this route.

This milestone uses synchronous host-object admission with fewer calls. The
review's proposed asynchronous web-message transport remains a separate
experiment; no parent message relay or origin-policy exception was introduced.

Eligible callbacks are `packetFromClient`, `packetFromServer`, `xtPacket`,
`packet`, `debug`, `pext`, `ping`, `gameReady`, and `disconnect`. Arguments retain
the individual path's JSON array and CLR conversion. Each notification still
reaches its existing bridge/plugin handlers individually, in FIFO order and
under its owning session context. Existing special handling for `gameReady`
remains in place.

Other calls flush pending notifications first. `modifyServers` retains its
synchronous return value. This is an admission barrier: it does not wait for
previously queued notification handlers to finish. Native-to-game calls also
flush the page's pending notifications before invoking ActionScript. The existing
re-entry guard and deferred drain prevent handlers running on the synchronous
host-object call stack.

## Bounds and failure behavior

| Boundary | Limit / policy |
| --- | --- |
| Batch | 32 entries, target 65,536 argument-JSON UTF-16 characters |
| Large individual notification | One entry may exceed the target, up to the existing 4 Mi-character limit |
| Serialized envelope | At most twice the individual limit plus 16 Ki characters, allowing JSON escaping |
| Native pending queue | 4,096 callbacks and 8 Mi argument-JSON characters across direct and batched callbacks |
| Page scheduling | One pending microtask; flush at the count/character boundary, control barrier, or end of the current turn |
| Native drain | Existing maximum 32 callbacks or approximately 8 ms per slice, checked after each handler |

Character limits estimate retained payload volume; parsed CLR/JSON objects add
memory overhead. The drain's time budget remains cooperative: a single expensive
plugin or packet handler can exceed it. Sparse events generally still require
one admission each; batching chiefly helps bursts within a JavaScript turn.

Admission validates the entire envelope before changing queue or sequence state.
Each document has a fresh routing token and an independent safe-integer sequence.
Stale tokens cannot alter a replacement document's stream. A sequence gap/replay,
queue overflow, failed negotiation, rejected acknowledgement, or ambiguous/lost
acknowledgement stops delivery. There is no retry that could duplicate a gameplay
event, and no silent fallback after negotiation. The owning session becomes
faulted, loses its logged-in state, and cancels its lifetime work. A replacement
session is required; other sessions remain independent. Pending callbacks discarded
at a terminal fault are counted. Page teardown/disposal discards its pending work.

Malformed/stale envelopes are rejected atomically. The production sender treats
a rejected acknowledgement as terminal and reports failure through the same
scoped host object. Diagnostics contain fixed aggregate names and generic failure
messages, never notification payloads, document tokens, or sequence values.

## Measuring the change

Batching defaults on for new Ruffle clients. For a same-build control, launch a
separate test instance with `--ruffle-direct-notifications`. This process-only
diagnostic switch selects the previous individual dispatch path; it does not
persist a preference or change Flash. Keep renderer, quality, scene, bot activity,
packet capture, visible players, animations, client count, and viewport equal.
Follow the [capture guide](ruffle-benchmark-capture.md) for repeated A/A then A/B
runs. The report records `notificationMode` and the fixed queue/batch limits.

| Aggregate | Interpretation |
| --- | --- |
| `NotificationBatches.sum` | Accepted batch count |
| `NotificationBatchEntries.sum` | Notifications admitted in batches; `count` is the number of batch observations |
| `NotificationDirectEntries.sum` | Callbacks admitted through individual dispatch, including nonbatch deferred controls |
| `NotificationBatchAdmissionMs` | Synchronous admission duration; `count` includes attempted batches |
| `NotificationBatchWireUtf16Chars` | Accepted serialized envelope sizes |
| `NotificationBatchOldestWaitMs` | Oldest entry's page-side wait at batch creation; excludes admission and handler time |
| `NotificationRejectedBatches`, `NotificationStaleBatches`, `NotificationSequenceErrors` | Rejections and ordering failures |
| `NotificationDiscardedOnFault.sum` | Pending native callbacks abandoned on a terminal transport fault |

Continue using callback queue depth/characters/age, `CallbackWaitMs`,
`CallbackHandlerMs`, and stage cadence. Overall outbound dispatch attempts are
`HostMessageUtf16Chars.count + NotificationBatchAdmissionMs.count`; negotiation
and terminal-failure signalling are not included. The comparison script reports
this as `OutboundHostCallsPerSecond`, alongside admitted notification rate and
the sanitized transport mode.

```powershell
.\tests\Compare-PerformanceCaptures.ps1 -BaselineReport .\direct.json -CandidateReport .\batched.json | ConvertTo-Json -Depth 5
```

The comparison permits different diagnostic modes/renderers; deliberately vary
only the intended factor. `ReportedConditionsMatch` checks recorded conditions,
not identical live traffic or a performance win. Lower crossing counts alone do
not prove lower frame times, GPU cost, or input latency.

## Verification

The JavaScript tests exercise ordering, bounded splitting, synchronous barriers,
lost/rejected acknowledgements, re-entry, direct mode, teardown and independent
documents. The native smoke exercises atomic admission, mixed control FIFO,
plugin event parity, session ownership, malformed/stale input, sequence errors,
both queue budgets, terminal cancellation, disposal and aggregate privacy.

The real Ruffle load smoke sends a notification burst through the production page
and native receiver and calls back into ActionScript from its first handler. Its
`-DirectNotifications` variant checks the individual path. The modern-shell smoke
uses the production sender and envelope parser with a synthetic child page and
receiver, through the actual scoped shared-frame host object; it also retains
untrusted-origin rejection and the existing UI responsiveness threshold.

ActionScript and the main runtime SWF did not change for P1.3. Authenticated
crowded combat, plugin workloads, prolonged soak, and shared-frame gameplay still
require operator acceptance before claiming smoother animation than Flash.

Validation commands (run from the repository root):

| Command | Configuration / result |
| --- | --- |
| `.\exodus.ps1 build -Configuration <configuration>` | Debug and Release: PASS, existing compiler warnings |
| `.\tests\Test-RuffleEngine.ps1 -Configuration <configuration>` | Debug and Release: PASS; includes batching, shared-frame responsiveness, hot-state, readiness, performance and preferences smokes |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration>` | Debug and Release: PASS, production page/native path and first-handler re-entry |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration> -DirectNotifications` | Debug and Release: PASS, individual path |
| `.\tests\Test-FlashLoadProgress.ps1 -Configuration <configuration>` | Debug and Release: PASS |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration <configuration>` | Debug and Release: PASS |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration <configuration>` | Debug and Release: PASS |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration <configuration>` | Debug and Release: PASS |
| `.\tests\Test-FlashActivation.ps1 -Configuration <configuration>` | Debug and Release: PASS |
| `.\tests\Test-HotStateBridge.ps1 -Configuration <configuration>` | Debug and Release: PASS on Flash and Ruffle |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration <configuration> -BotDirectory .\app\Bot` | Debug and Release: PASS, old-file loading and current-format round trips |
| `.\tests\Test-UpdateService.ps1 -Configuration Release` | PASS |
| `.\tests\Test-StartupDiagnostics.ps1 -Configuration Release` | PASS |
| `.\tests\Test-UpdaterMerge.ps1 -Configuration Release` | PASS |
| `.\tests\Test-PerformanceCaptureComparison.ps1` | PASS, including separate batch-attempt and admitted-entry rates |
| `node --test desktop-ui/tests/ruffleNotifications.test.mjs desktop-ui/tests/ruffleDiagnostics.test.mjs` | PASS, nine tests |
| `.\exodus.ps1 installer` | PASS via the existing `-sval` fallback after WiX ICE validation exit 204; ICE validation unavailable |
| `git diff --check` | PASS |
