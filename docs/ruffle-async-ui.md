# P1.4: async UI reads and bridge compatibility

Ruffle location reads can now yield the native UI thread while waiting for the
game. The migrated paths are modern-shell `location.refresh`, `location.pads`,
and the classic cell/pad dropdown reads. Both transports use the same existing
game callbacks and result conversions. This milestone provides a staged async
boundary; crowded-room animation gains remain unmeasured.

## Invocation ownership and ordering

`RuffleFlashBridge.CallAsync<T>` is an internal, cancellation-aware entry point.
`GameBridgeUiAdapter` selects it for Ruffle. Flash and third-party synchronous
bridges retain their existing `IFlashBridge` implementation and STA calling
convention. No ActiveX call is moved onto a worker thread.

Ruffle async and synchronous calls share one per-bridge FIFO. Arguments are
serialized before admission, so later mutation of an argument array cannot
change queued work. The queue posts to the owning control and issues one script
at a time. Async callers await completion without `Application.DoEvents`,
`Thread.Sleep`, or `Control.Invoke` waits. Background synchronous callers wait
on their own thread; legacy synchronous UI callers retain a pumping compatibility
wait. The public bridge interface, command types, GBot serialization and internal
assembly identity remain intact.

Notification handlers remain deferred on the owning UI thread. A drain guard
prevents a compatibility wait inside one handler from running the next handler
before it returns. The existing notification FIFO, plugin argument shapes,
count/time slices and P1.3 admission barriers are retained.

| Boundary | Policy |
| --- | --- |
| Pending plus active invocations | Maximum 32 per bridge |
| Retained serialized script characters | Maximum 16 Mi UTF-16 characters, including the active request |
| Individual envelope and response | Existing 4 Mi-character checks |
| Deadline | 15 seconds from queue admission; includes dispatch wait and script completion |
| Admission overflow | Explicit failure; no execution and no retry |
| Cancelled/expired before issue | Complete the caller and skip the queued request |
| Cancelled after issue | Complete the caller promptly; retain the lane until actual completion or terminal timeout |
| Issued timeout | Close the invocation queue and notification transport; fault and cancel the owning session |
| Disposal | Cancel outstanding callers, discard queued work, and ignore late results |

Character budgets estimate serialized payload retention; parsed objects and
task bookkeeping add overhead. Deadlines use bounded per-request timers, and
the script-wait timer is cancelled when the actual operation completes.
Cancellation cannot undo an ActionScript side effect already issued. Holding
the lane prevents overlapping work or automatic replay after an ambiguous result.
An issued timeout requires a replacement client session. Other clients retain
their own queues and cancellation state.

Internal async failures propagate to the UI action boundary. Modern requests
receive the existing structured error response; a superseded read receives
`ACTION_CANCELLED`. Legacy calls retain their default-on-failure behavior.
Expected run cancellation does not emit a bridge-error notification.

## Session, run and document lifetimes

`GameUiReadOperation` captures its session, map reference, configuration and UI
selection. Each awaited read checks ownership before reading and before using
its result. Active-client changes, a replacement read, logout/identity changes,
configuration replacement, shell cancellation and session disposal invalidate
the operation. A changed map reference or a faulted/closing session also prevents
the result from updating choices or caches.

Bot startup/workers carry a captured, session-bound run cancellation context.
The settings worker uses its own captured lifetime. A synchronous bridge call
enqueued by an old run therefore keeps that run's token; it cannot acquire a
replacement run's token. Lifecycle cleanup starts outside the cancelled run's
bridge context so stop/restoration work can still execute. Frame callbacks also
start outside a bot run's cancellation context. These are internal execution
scopes, with no new serialized GBot properties.

The modern shell supports an optional internal `IAsyncModernUiApplication`.
Existing synchronous application implementations remain supported. Its request
dispatcher awaits one action before dispatching the next, yielding the native
UI loop while preserving request/response order. A trusted document navigation
cancels its previous document lifetime and clears old pending requests. Disposal
also cancels that lifetime. Results and errors from the old document are not
posted into its replacement. Trusted-origin validation remains in force.

P1.5 adds the shell's [request-admission budget and cooperative scheduling](ruffle-shared-shell-scheduling.md).
Awaiting a slow request still delays following shell actions, even though
native paint/input messages can run. Startup/attachment, credential fill,
profile reads, movement and other unmigrated UI operations retain their
synchronous paths. This milestone does not remove every UI pumping wait.

## Diagnostics and acceptance

The opt-in capture adds fixed aggregates:

- `BridgeAsyncCalls`: internal async API attempts, rather than completed scripts.
- `BridgeCompatibilityWaitMs`: elapsed compatibility waits, including queue wait.
- `BridgeInvocationQueueDepth`: outstanding-request samples; `max` identifies the
  observed peak, including the active request.

Continue using `BridgeUiWaitMs`, `BridgeExecuteMs`, total round trips, callback
queue age and stage cadence. Compare repeated Release runs under equal scenes
using the [capture guide](ruffle-benchmark-capture.md). UI yielding alone does not
prove reduced renderer/GPU time or improved animation frame times. Diagnostics
add no script bodies, packet data, room/account labels or cancellation tokens.
`BridgeUiWaitMs` includes invocation-queue delay. `BridgeExecuteMs` now spans
script issue through UI-side completion handling; envelope serialization and
response decoding remain in the total round trip. Match application hashes
when comparing captures because these subphase boundaries changed in P1.4.

`Test-AsyncGameUi.ps1` exercises UI ticks during an awaited script, FIFO ordering,
both queue budgets, pre-issue expiry, cancellation while issued, terminal timeout,
late results, mixed native async/background legacy/UI legacy callers, frozen
arguments, stopped-run cancellation and stale UI/configuration results.
`Test-RuffleLoadProgress.ps1` exercises the actual Ruffle page's async callback
without a compatibility-wait sample, alongside synchronous FPS/readiness and
notification-handler re-entry. The trusted shared-frame smoke exercises the
optional async application boundary, FIFO responses, UI ticks, disposal and
untrusted-origin rejection.

No ActionScript or main SWF change is needed. Authenticated combat, long-running
soak, crowded-room performance, and interactive cell/pad dropdown behavior in
both themes still need operator acceptance. Offscreen smoke windows use 960×620;
they do not qualify the complete visual/theme behavior of the running client.

## Validation commands

Commands ran from the repository root. `<configuration>` below means both Debug
and Release. Checks use synthetic/offscreen clients and repository-controlled
compatibility inputs; no existing Grimoire process was modified or stopped.

| Command | Result |
| --- | --- |
| `.\exodus.ps1 build -Configuration <configuration>` | PASS, existing compiler warnings |
| `.\tests\Test-RuffleEngine.ps1 -Configuration <configuration>` | PASS, including new async UI, existing notification/hot-state/readiness/capture, and trusted shared-frame checks |
| `.\tests\Test-AsyncGameUi.ps1 -Configuration Debug` | PASS independently; also included in both combined engine runs |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration>` | PASS, actual Ruffle async and compatibility paths, notification order and re-entry |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration> -DirectNotifications` | PASS |
| `.\tests\Test-FlashLoadProgress.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-MultiClientBotIsolation.ps1 -Configuration <configuration>` | PASS, concurrent synthetic runs, active-client switches and independent stop |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-FlashActivation.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-HotStateBridge.ps1 -Configuration <configuration>` | PASS on Flash and Ruffle |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration <configuration> -BotDirectory .\app\Bot` | PASS, old-file loading and round trips |
| `.\tests\Test-UpdateService.ps1 -Configuration Release` | PASS |
| `.\tests\Test-StartupDiagnostics.ps1 -Configuration Release` | PASS |
| `.\tests\Test-UpdaterMerge.ps1 -Configuration Release` | PASS |
| `node --test desktop-ui/tests/ruffleNotifications.test.mjs desktop-ui/tests/ruffleDiagnostics.test.mjs` | PASS, nine tests |
| `.\exodus.ps1 installer` | PASS via existing `-sval` fallback after WiX ICE validation exit 204; ICE validation unavailable |
| `git diff --check` | PASS |

The existing shared-frame 750 ms response threshold remains unchanged. No
authenticated performance or interactive theme acceptance result is implied.
