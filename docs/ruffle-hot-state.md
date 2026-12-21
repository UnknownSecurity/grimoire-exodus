# Scoped Ruffle reads and scalar option transitions (P1.2)

P1.2 reduces repeated boundary crossings in compound polling decisions. The
optimization is automatic for a ready, logged-in Ruffle session whose rebuilt
bootstrap advertises `hotStateProtocol: 1`. Flash and older/custom bridges retain
their direct synchronous reads and existing option callbacks. No GBot fields,
command names, command order or assembly identity change.

## Read contract

`GetHotState` is an additive synchronous callback returning a closed, versioned
JSON object. It reads current health/max health, mana/max mana, player state,
target-present/self flags, walk speed, cutscene count and map-loaded status.
It returns `ready: false` during login, disconnect, map loading or unavailable
game objects. It does not read avatar lists, credentials, room names, inventories,
quest state or skill cooldowns.

The C# coordinator batches only explicit **synchronous evaluation scopes**:

- A `WaitUntil` prerequisite plus condition.
- A safe skill's current/max resource calculation.
- The multi-field portion of the options loop when magnet, untarget or cutscene
  options require additional reads. The ordinary one-field walk-speed check
  remains direct when those options are off.

The first supported read lazily requests a snapshot; following supported reads
in the same scope use it. The scope pins its owning session, rejects another
thread/session, drops its data at disposal, and is disposed before any await in
these callers. It never supplies cached command results. Public getters outside
these scopes continue to read directly, including unscoped combat checks.

Samples older than **100 ms**, measured conservatively from the request start,
are not reused. Native game mutations invalidate a scope; incoming notifications
invalidate at ingress and again when deferred handlers run. Progress, ping,
aggregate performance batches and the startup-renderer observation are excluded.
Login, bootstrap/lifecycle, bot configuration/start/cancel, settings-worker
replacement/stop and disposal also invalidate. A malformed, missing, slow or
not-ready response falls back to the original getter. A rejected response is
attempted once in that scope; another evaluation can retry. An expired successful
sample may be refreshed within a still-running synchronous evaluation.

There is no sampling timer or snapshot retained between polling iterations. This
avoids silently converting every public `Player` getter into a global time-based
cache. A one-field scoped decision can still pay for a larger payload, and a
rejected snapshot adds a request before fallback. Measure real workloads before
expanding the scope or changing its freshness budget.

## Option-write contract

`ApplyHotOption` accepts only three scalar settings and acknowledges the requested
value after checking the effective game value:

| Name | Meaning | Optimized caller |
| --- | --- | --- |
| `animations` | Boolean disable-animations value | `OptionsManager.DisableAnimations` assignment |
| `worldVisible` | Boolean world visibility, inverse of Lag Killer | `OptionsManager.LagKiller` assignment |
| `walkSpeed` | Integer walk speed | The existing walk-speed setter/check |

ActionScript performs the field write only when the actual value differs. World
visibility also keeps the existing cutscene visibility flag synchronized. A
successful no-change acknowledgement is distinct from a performed transition.

The native coordinator coalesces duplicate animation/visibility assignments from UI bindings only
when value, invalidation epoch and acknowledgement match, within **100 ms** of
confirmation. It never treats an unacknowledged, mismatched or superseded result
as applied. After that window or any invalidation it reconciles through the
callback again; it does not suppress assignments indefinitely based on remembered
intent. Failure falls back to the original scalar callback.
Walk-speed requests always reach reconciliation, so a freshly observed mismatch
cannot be skipped because of a recent acknowledgement; unchanged values still
avoid an ActionScript field write.

Avatar hiding and skill-range changes remain forced operations because new
avatars and class/skill replacements invalidate value-only assumptions. Magnet,
cutscene skipping, packet/provoke traffic, movement and skill use remain actions.
The explicit avatar, range, animation and lag-killer force helpers retain their
original callbacks. Neither snapshots nor option coalescing hide players or
disable animations on their own.

The settings worker captures its session and option state, starts without holding
its state lock across bridge calls, and rechecks cancellation/ownership after
pumped reads and before later actions. A stopped/replaced worker cannot continue
the remaining settings operations using a newer run's option state.

## Measurement and acceptance

The [capture report](ruffle-benchmark-capture.md) adds fixed aggregate counters:

| Metric | Meaning |
| --- | --- |
| `HotStateFetches` | Snapshot RPC attempts, including rejected responses |
| `HotStateServedReads` | Individual facade reads served, including the initiating read |
| `HotStateFallbackReads` | Scoped supported reads that fell back; excludes ordinary unscoped/unsupported-bridge reads |
| `OptionWriteRequests` | Acknowledged-option RPC attempts |
| `OptionWritesApplied` | Valid acknowledgements reporting a field transition |
| `OptionWritesAlreadyCurrent` | Valid acknowledgements reporting no field change |
| `OptionWritesCoalesced` | Duplicate assignments skipped within the confirmed native window |

Metadata records bootstrap capability, whether scoped Ruffle reads are supported,
and both 100 ms budgets. A capability flag does not establish that a run used the
optimized callers; inspect counters. Snapshot contents and option values are not
included in reports. Legacy force calls are part of ordinary bridge totals and
are outside the new option-write counters.

A compiled synthetic fixture measured a two-field health/max-health decision:
Ruffle made **one** native round trip, while Flash retained **two**. The same
fixture verified exactly one game-field write for two identical animation/speed
requests, and transition-only world-visibility reconciliation. These are contract
and crossing-count results, not animation-FPS results.

Run the normal [controlled benchmark](ruffle-benchmark-capture.md) with players
visible, animations on, equal renderer/quality/cap, identical bot/options workload
and repeated runs. Compare bridge rate, fallback count, queue age, CPU and stage
cadence together. Fewer crossings do not establish smoother presentation, and
frequent invalidations or slow/missing snapshots can reduce the benefit. No
authenticated crowded-room performance improvement is claimed by this milestone.

## Validation

```powershell
.\tests\Test-HotStatePolling.ps1 -Configuration Debug
.\tests\Test-HotStateBridge.ps1 -Configuration Debug
.\tests\Test-RuffleEngine.ps1 -Configuration Debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot
```

The polling smoke is part of `Test-RuffleEngine.ps1`. It checks coherent reads,
deadline/mutation/login invalidation, malformed/unsupported fallback, session
isolation, option acknowledgement/retry, forced operations, report privacy and
settings cancellation from inside a pumped read.

The separate bridge fixture requires the reviewed Flex/Flash Player authoring
inputs described in `game-client/README.md`. It compiles
`tests/fixtures/HotStateFixture.as` into ignored repository output, then runs each
engine in its own WinForms test process. It tests the production ActionScript
implementation against synthetic objects, including loading/disconnected states;
it never logs into an account or attaches to a running Grimoire process. An
explicit `-SwfPath` can use a previously built fixture. The authoring script's
custom `-EntryPoint` requires an explicit output path, protecting the shipped
bootstrap from accidental fixture replacement.
