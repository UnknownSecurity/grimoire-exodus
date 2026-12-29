# SDK 1.2 review and independent MCP client verification

The official plugin passes an end-to-end test using the official
[`@modelcontextprotocol/sdk`](https://github.com/modelcontextprotocol/typescript-sdk)
TypeScript client, pinned to 1.32.3 in `tests/mcp-client/package-lock.json`.
The test runs in a separate Node process and uses its real `Client` and
`StreamableHTTPClientTransport`. It does not replace the transport with hand-written
JSON-RPC requests.

The test host compiles the exact embedded `OfficialMcp` source against the public
SDK, calls its actual `Initialize` and `RunAsync`, and uses its native Start,
Stop and permission controls through the production UI service. The plugin's
HTTP listener, token authentication, protocol dispatcher and tool catalog are the
shipping implementation. Game services use the production SDK's in-memory test
context. A test-only long combat operation makes cancellation deterministic.

The bearer token travels through a private child-process pipe. It is not placed
in process arguments, persisted in files or printed by the runner. Test processes
and temporary assembly probes are cleaned up. No running Grimoire process,
account, external bot, vault, real game packet or private log is accessed.

## Verified flows

- Version negotiation to MCP 2025-06-18, initialization, initialized notification,
  ping, session headers and discovery of all 30 tools.
- All 30 tools invoked through the independent client. SDK state is inspected
  independently in the host to confirm option, map, inventory, bank and bot-state
  changes rather than accepting the tool response alone.
- Read-only default; enabling native permission; rejection of invalid argument
  types and unknown tools; SDK range failures; running-bot gameplay exclusion.
- Client AbortSignal cancellation reaches the in-flight SDK operation through
  the real `notifications/cancelled` path. Native permission revocation also
  cancels pending mutations.
- Deleting an MCP session during an in-flight operation returns 204 and cancels
  that call. Fresh sessions reconnect successfully.
- Restart rotates credentials, the previous token is rejected, the new token
  reconnects, and closing the official plugin window shuts down the server.

## Bugs fixed by review

| Finding | Fix and regression coverage |
| --- | --- |
| Session deletion cancelled a dictionary while iterating it. Cancellation can finish a tool synchronously and remove its entry, aborting the DELETE response. | Cancel a snapshot of pending operations. The independent client reproduced the failure during an in-flight call, then passed after the fix. |
| A request could capture a session just before DELETE/expiry and register a tool after revocation. | Mark sessions terminated before cancellation/removal and recheck at request registration. A captured-session regression rejects the late request. |
| Bank swap could report success immediately when both destination names were already present. | Wait for both source names to disappear as well as both destination names to appear. Reject identical names. A production-path fake-bridge test holds the request pending until movement is observed. |
| Jump aliases `Wait` and `Blank` moved to `Enter` through the existing bridge, but the SDK waited for the original alias. | Normalize the alias before dispatch, simulation and acknowledgement. The production-path test reproduced the timeout and now passes. |
| A suppressed skill request could report successful dispatch while the existing player helper only cancelled auto-attack. | Reject single-skill calls while skills are suppressed; kill waits for the existing skill gate before acquiring a target. The existing game suppression flag is preserved. |
| Cancelled combat cleanup could wait indefinitely behind a blocked UI dispatcher and later act on the client. | Bound queued cleanup to two seconds, retaining the existing per-session/bot guards. An isolated blocked-dispatcher test confirms bounded completion and no late target mutation. |
| A disposed plugin form did not reliably complete its `Closed` task; a root without a native handle could create UI on a worker thread. | Complete closure and release registrations on disposal, and require an established UI dispatcher. Native harness regressions cover both cases. |

The internal SDK context accepts a `Control` dispatcher so its real implementation
can be exercised with an isolated Form. Production still supplies Root. No public
SDK interface, GBot command, serializer allowlist, assembly identity, game callback
or ActionScript artifact changes in this review.

## Commands and results

Both configurations pass these commands from the repository root:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-OfficialMcpClient.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-PluginSdk.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-PluginStudio.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-HotStatePolling.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug -BotDirectory .\app\Bot

.\exodus.ps1 build -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-OfficialMcpClient.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-PluginSdk.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-PluginStudio.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-HotStatePolling.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release -BotDirectory .\app\Bot
.\tests\Test-UpdateService.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-StartupDiagnostics.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-UpdaterMerge.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
.\tests\Test-FlashActivation.ps1 -Configuration Release -OutputDirectory .tools/sdk12-review-release
dotnet build .\examples\plugins\OfficialMcp\OfficialMcp.csproj -c Release
dotnet build .\examples\plugins\OfficialControlCenter\OfficialControlCenter.csproj -c Release
```

The additional command
`.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk12-review-debug`
initially failed twice at its packet-spammer
progress check, then passed on an isolated rerun without code changes. An earlier
build also passed that check. This timing-sensitive result is recorded rather than
treated as proof that the test is stable. Multi-client bot isolation, SDK ownership
checks and the legacy GBot compatibility suite pass in both configurations.

This packet-spammer failure was subsequently diagnosed and fixed; see
[the stability investigation](packet-spammer-stability.md) for the worker-context
root cause, deterministic regressions, 60 consecutive isolation passes and full
Windows release-suite results.

The MCP test restores integrity-pinned npm dependencies with scripts disabled;
it requires Node with native fetch support and a Windows .NET Framework 4.8 build.
All gameplay regression data is synthetic. The production-path bridge harness
checks UI thread/session ownership, jump aliases, swap acknowledgements, skill
suppression, queued cancellation and cleanup deadlines without loading a SWF.

Live-account gameplay and interoperability with individual model-provider apps
remain outside this verification. Protocol interoperability with the independent
official MCP client is verified. No publishing or installation was performed.
