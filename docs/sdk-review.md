# SDK and bot logic review

This review covers SDK 1.1. See [SDK 1.2](sdk-1.2.md) for the additive gameplay,
native UI and official MCP implementation prepared for the 1.10.0 prerelease.

Scope: public SDK, Plugin Studio/compiler/loader, client ownership, bot lifecycle,
configuration use and safe legacy GBot serialization. This review did not execute
private bots or interact with a live account.

| Area | Finding | Outcome |
| --- | --- | --- |
| SDK compatibility | Adding required members to `IPluginContext` or `IBotService` would break existing implementations. | Added optional `IPluginServices`; original interfaces, entry markers and SDK assembly version remain unchanged. |
| Cancellation | Simulated bot operations ignored host lifetime cancellation; delays only observed the caller token. | Both paths now observe host lifetime. Queued UI operations check cancellation before executing. |
| Observation | Each plugin previously needed its own polling, timeout and disposal logic. | Added sequential bot observation and finite bot/game predicate waits. No engine event handlers or per-packet work are installed. |
| State reads | Most native player scalars cross the synchronous game bridge. Repeated polling can add UI/bridge load. | New game snapshots read only cached scalar state from the captured client; no new bridge contract or SWF rebuild is needed. |
| Storage | Plugins had a raw data directory but no common persistence helper. | Added leaf-key, per-file bounded UTF-8 storage using `AtomicFile`, with memory storage in tests. Raw full-trust filesystem access is unchanged. |
| Legacy GBots | `BotJson` and its binder preserve legacy assembly names and reject DLL-defined command types. | No model, command namespace, serializer setting, ordering, default, or allowlist changes. Existing compatibility and external-type rejection checks pass. |
| Bot ownership | `BotRunContext` captures configuration and cancellation; lifecycle transitions use `_runTransition`, and session scopes follow asynchronous work. | Kept these contracts unchanged and ran concurrent client/bot isolation tests. |
| Lifecycle observability | `Start`/`Stop`/`Pause`/`Resume` schedule work. Idle is not proof of drained workers, successful completion, or a particular request's outcome. | New waits explicitly return observed conditions. No automatic stop/load/restart pipeline was added. |
| Remaining configuration coupling | `Activate` and `CheckQuests` capture a run configuration, while some helpers and drop/quest event handlers still read `Configuration`, including across awaits. | Existing lower-level APIs must avoid replacing configurations during a run or draining transition. A future run-identity/lifecycle contract needs dedicated regression tests before exposing mutable configuration services. This update does not broaden that access. |
| GBot loading cost | The existing SDK `LoadAsync` bounds file size and uses the safe serializer, but performs file reading/deserialization inside UI dispatch. | Deferred moving loading off-thread until document replacement and transition ownership can be designed together. Avoid calling Load in polling callbacks. |
| Plugin cleanup | Both plugin contracts run in-process. Loaded assemblies remain until process exit and cooperative Stop cannot terminate arbitrary code. | Discovery and native plugin loading are unchanged. New APIs do not claim process isolation. |

## Shipped example

`examples/plugins/BotRunMonitor.cs` exercises optional game/storage services and
bot observation. Studio loads its embedded source from the existing project
request with an explicit, validated example identifier. Loading the example does
not read or replace saved drafts. The frontend requires saving edits before
switching, and preserves the current project on a host error.

The monitor intentionally reports suspected stalls rather than completed work:
command indices can loop, jump, or remain unchanged during valid long operations.
It invokes no bot controls and saves counts without account or bot identity.
Its deterministic self-test exercises the monitor logic without game actions.

See [the implementation plan](sdk-expansion-plan.md) and
[API documentation](plugin-development.md) for contracts and limits.
