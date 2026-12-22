# SDK 1.1 (unreleased source changes)

- Added optional cached game-state and plugin text-storage services while keeping
  the existing SDK interfaces and assembly identity unchanged.
- Added cancellation-aware bot observation and finite waits for bot/game conditions.
- Bot snapshots include readiness and observation time. Plugin delays and simulated
  operations now honor host lifetime cancellation.
- Plugin Studio includes a Bot Run Monitor example, self-test, SDK 1.1 completion
  suggestions and API documentation. The monitor reports suspected stalls and
  saves count summaries without changing the bot state.
- Legacy command types, GBot serialization, command ordering, bot lifecycle and
  native DLL plugin contracts are unchanged. No release or application version
  change is made by this SDK update.

See [plugin development](../plugin-development.md) for API contracts and use.
