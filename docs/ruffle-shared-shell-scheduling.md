# P1.5: bounded shared-shell admission and scheduling

The modern shell now bounds outstanding UI requests at both ends of its bridge.
Admitted actions execute in FIFO order, with short dispatch turns that yield to
Ruffle callbacks and native UI messages. Replaceable state publications are
coalesced. This addresses host backlog and scheduling overhead; crowded-room
animation gains remain unmeasured.

## Admission and responses

| Boundary | Limit / policy |
| --- | --- |
| Browser pending requests | 64 and 2 Mi serialized message UTF-16 characters |
| Native outstanding requests | 64 and 2 Mi message UTF-16 characters, including the active action |
| Individual message | Existing 256 Ki-character limit, also checked before sending |
| Queued native action | Expires after 9 seconds before execution |
| Ordinary browser response wait | Existing 10 seconds |
| Native picker/confirmation response wait | Existing modal exceptions retained; these requests still consume capacity |

Character accounting estimates payload volume rather than total heap allocation.
Native admission counts the received JSON length. Active UI work holds its slot
until its action task returns, including after document cancellation. Clearing
pending work releases only actions that have not started. Ruffle script work
retains its separate [P1.4 invocation budget](ruffle-async-ui.md).

Excess valid requests receive `UI_BUSY` with `retryable: true` and never execute.
Closed surfaces reject admission with `UI_UNAVAILABLE`. The browser exposes
`BridgeRequestError`, preserving `Error.message` plus `code` and `retryable`.
There is no automatic replay of user actions. `REQUEST_TIMEOUT` does not authorize
retry: an accepted native action may already have executed.

Outstanding IDs are unique within a document generation. A duplicate is not
enqueued. Its `DUPLICATE_REQUEST` error has a null ID so it cannot incorrectly
settle the original promise. An expired queued action receives `REQUEST_EXPIRED`
and does not start. Rejections can arrive before earlier accepted actions finish;
accepted action responses remain FIFO.

The browser releases accounting and timers on success, host error, timeout,
encoding failure or send failure. It snapshots parameters before sending and
rejects oversized/circular input without creating a pending entry. `pagehide`
rejects outstanding promises and closes that bridge instance. Late replies
cannot settle a newer request. Modal dialogs remain allowed to wait for user
dismissal once started; the native age limit applies while they are queued.

## Scheduling and lifecycle

The dispatcher processes at most four actions or approximately 4 ms per turn,
checking the clock after each action. It posts the next turn after a deferred
1 ms wake, including the initial turn. This ends an uninterrupted WinForms posted
callback chain and gives other queues opportunities to run. Async actions are
awaited before later shell actions execute; their elapsed wait also consumes the
turn's time allowance. Ruffle retains its independent maximum 32 callbacks /
approximately 8 ms, deferred continuation and non-reentry guard.

Fairness is cooperative. A synchronous action, plugin handler or compatibility
wait can exceed its slice; the budgets do not preempt application code. A slow
active shell action still delays following shell actions. No priority lane
reorders stop/start, movement, settings, close or other user commands. Viewport
and tooltip requests also retain their execution order.

Action-triggered, root-triggered and periodic state publications share one
pending publication and a minimum 100 ms start interval. Initial publication is
deferred promptly. Force requests preserve sending unchanged state while joining
the same scheduling budget. This coalesces snapshots without coalescing user
actions or their acknowledgements. Explicit `app.getBootstrap` requests still
produce their own responses.

Trusted navigation cancels old deferred wakes and active request lifetimes,
clears pending work and resets publication state. Each admitted request retains
its document token and generation, so its old completion cannot release a new
document's same-ID reservation or post an old reply. Disposal and shell failure
also stop admission and abandon pending work. Existing trusted-document/frame
checks remain in force.

The game bridge, GBot command/serialization contracts, x86 Flash activation and
ActionScript callbacks are unchanged by P1.5. No SWF rebuild is needed. The
frontend bundle was regenerated from the current working tree so browser-side
bounds ship alongside native admission. Unrelated frontend source work was
preserved.

## Diagnostics and verification

The opt-in capture adds fixed aggregates:

- `ShellAdmissionRejected`: valid requests refused at admission, excluding duplicates.
- `ShellDuplicateRejected`: outstanding-ID conflicts.
- `ShellExpiredRequests`: queued actions skipped before execution.
- `ShellAbandonedRequests`: pending actions discarded during lifecycle cleanup.
- `ShellOutstandingUtf16Chars`: sampled pending-plus-active character reservations.
- `ShellSchedulingYields`: deferred dispatch turns scheduled.
- `ShellStateCoalesced`: publication requests joined into a pending publication.

`shellQueue.peak` now includes the active request. Existing queue-wait, handler,
state-build and heartbeat counters remain available. Match application hashes
when comparing captures because this queue-depth boundary changed. Reports add
no request IDs, parameters, account/room labels, scripts or packet bodies.

The shared-frame smoke exercises the production sender, production Ruffle native
receiver and callback drain, and actual trusted shared-frame COM binding. A held
shell action fills admission before a burst. Excess requests receive busy errors;
duplicates cannot settle an admitted request. Both shell actions and Ruffle
callbacks must progress while backlogged, preserve FIFO values/responses and
allow UI timer ticks. Synchronous callback re-entry is checked after the burst
so it does not hold the first measured handler open while the browser is still
sending notifications. The existing 750 ms single-action threshold is retained.

Browser tests cover count/character bounds, modal accounting, encoding/send
failures, error metadata, timeout/late-reply cleanup and page teardown. Native
checks cover active-work accounting, duplicates, cleanup and expiry before
execution. These are synthetic checks; authenticated crowded combat, sustained
multi-client load and rendering/input latency still need controlled acceptance
using the [capture guide](ruffle-benchmark-capture.md).

## Validation commands

Commands ran from the repository root unless noted. `<configuration>` means both
Debug and Release. No existing Grimoire process was modified or stopped.

| Command | Result |
| --- | --- |
| `npm test` in `desktop-ui` | PASS, 25 tests |
| `npm run build` in `desktop-ui` | PASS, typecheck and production bundle |
| `npm run test:ui` in `desktop-ui`, with `GRIMOIRE_UI_USE_BUILD=1` | PASS, 31 tests, including 960×620 dark/light media emulation; screenshots inspected |
| `.\exodus.ps1 build -Configuration <configuration>` | PASS, existing compiler warnings |
| `.\tests\Test-RuffleEngine.ps1 -Configuration <configuration>` | PASS, including new admission/fairness and existing async, notification, hot-state, readiness/capture and trusted-frame checks |
| `.\tests\Test-ModernRuffleUiResponsiveness.ps1 -Configuration Debug` | PASS independently; combined suite also runs it in both configurations |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration <configuration> -DirectNotifications` | PASS |
| `.\tests\Test-FlashLoadProgress.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-MultiClientBotIsolation.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-FlashActivation.ps1 -Configuration <configuration>` | PASS |
| `.\tests\Test-HotStateBridge.ps1 -Configuration <configuration>` | PASS on both engines |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration <configuration> -BotDirectory .\app\Bot` | PASS, old-file loading and round trips |
| `.\tests\Test-UpdateService.ps1 -Configuration Release` | PASS |
| `.\tests\Test-StartupDiagnostics.ps1 -Configuration Release` | PASS |
| `.\tests\Test-UpdaterMerge.ps1 -Configuration Release` | PASS |
| `.\exodus.ps1 installer` | PASS via existing `-sval` fallback after ICE validation exit 204; ICE validation unavailable |
| `git diff --check` | PASS |

Playwright initially could not launch because its browser binary was absent.
Its test browser was installed under ignored repository tooling, then all UI
checks passed against the production bundle. No downloaded tooling or test
artifacts belong in the tracked payload.

To repeat the production-bundle UI check with the repository-owned test browser:

```powershell
$env:PLAYWRIGHT_BROWSERS_PATH = [IO.Path]::GetFullPath('.\.tools\playwright-browsers')
$env:GRIMOIRE_UI_USE_BUILD = '1'
Push-Location .\desktop-ui
try {
    npx playwright install chromium --only-shell
    npm run test:ui
} finally {
    Pop-Location
}
```
