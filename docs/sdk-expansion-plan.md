# SDK 1.1 review and implementation plan

This records the completed SDK 1.1 work. The subsequent 1.10.0 prerelease
implementation is documented in [SDK 1.2](sdk-1.2.md), including gameplay services,
native UI and official SDK consumer plugins.

## Review

The existing SDK has a useful client-bound bot facade, a Roslyn C# 7.3 compiler,
and separate live and simulated execution. The legacy plugin entry point and
GBot serializer are independent contracts and should remain unchanged.

The main gaps are reusable observation, bounded waits for asynchronous lifecycle
requests, cached game readiness, and plugin-owned persistence. Consumers currently
have to implement these independently or reach into static native APIs.
`PluginContext` also skips lifetime cancellation in simulated operations and its
delay only observes the caller token. These paths need the same cancellation
rules as live operations. The simulator should return detached snapshots.

Bot lifecycle requests intentionally schedule work rather than await completion.
`IsRunning == false` does not distinguish pause, stop, failure, or completion.
Command indices can repeat, loop, and jump. A monitor must describe observations
and suspected stalls without claiming successful completion or progress totals.
Changing this engine contract during an SDK expansion would widen the regression
surface unnecessarily.

## Implementation sequence

1. Preserve `IPlugin`, `IPluginContext`, `IBotService`, SDK assembly identity,
   native plugin contracts, bot commands, and GBot serialization. Add an optional
   `IPluginServices` capability interface and explicit discovery helper.
2. Add detached cached game snapshots (readiness, login, engine, ping, map ID),
   cancellable bot observation and predicate waits with finite timeouts and
   bounded polling. Do not add bridge calls or packet subscriptions to polling.
3. Add asynchronous text storage under the existing plugin data directory with
   strict leaf keys, bounded UTF-8 payloads, atomic writes, and an in-memory
   simulator. Test mode must not write into the user's data directory.
4. Ship a Bot Run Monitor source example through Plugin Studio. Observe running
   transitions and command changes, alert once per suspected stall, and save a
   small summary. Never start, pause, stop, reload, or resume a user's bot.
   Include a deterministic self-test and refresh Studio completions.
5. Compile the example with the same compiler and exercise Plugin Studio's
   asynchronous build/test pipeline. Verify old context implementations, legacy
   plugins, cancellation, timeout, storage bounds, and GBot compatibility.

## Validation and limits

Use a separate repository-local Debug output so existing processes stay untouched.
Run `Test-PluginStudio`, added SDK smoke coverage, legacy compatibility against
`app/Bot`, and client/bot isolation smoke tests. Run frontend tests and production
build for the Studio integration, then `git diff --check` and `graphify update .`.
Manual UI and live gameplay checks must be reported separately from simulation.

Deferred: arbitrary game actions, custom serialized GBot commands, lifecycle
completion guarantees, automatic restart/repair, and plugin isolation. Those need
separate contracts and broader bridge/lifecycle validation. SDK plugins still run
in-process with full trust; storage bounds apply to this convenience API.

Implementation is complete. See [review findings](sdk-review.md),
[API documentation](plugin-development.md) and
[validation results](validation/sdk-1.1.md).
