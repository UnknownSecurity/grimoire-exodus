# SDK 1.1 validation

All application builds and native smoke scripts used isolated output:
`.tools/sdk-expansion-debug`. Existing Grimoire processes were not launched,
modified, stopped or attached to. GBot compatibility used only `app/Bot` and the
test suite's synthetic fixtures. No private bot locations were scanned.

## Passing checks

From the repository root:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-PluginSdk.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-PluginStudio.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-ClientSessionIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -OutputDirectory .tools/sdk-expansion-debug -BotDirectory .\app\Bot
git diff --check
graphify update .
```

SDK smoke coverage includes original context implementations, stable assembly
identity, immediate matching, invalid arguments, finite timeouts with hung reads
or delays, caller/lifetime cancellation, sequential callbacks, detached snapshots,
UTF-8 round trips, atomic replacement, leaf-key rejection, byte limits, missing
reads and deletion. Simulated storage uses memory. Disk checks use an owned,
temporary directory inside the isolated build output.

The SDK test compiles the actual embedded Bot Run Monitor source through
Plugin Studio's asynchronous build/test pipeline and checks its assertions.
It also invokes Run with scripted snapshots, verifies cancellation and checkpoint
storage, and asserts that the plugin never calls bot control methods or writes
the synthetic bot identity to output.

In `desktop-ui`, `npm test` passes all 27 unit tests, and `npm run build` passes
Vue/TypeScript checking and produces the packaged frontend. The three new
`tests/ui/plugins.spec.ts` browser checks pass against the production bundle.
The two existing carousel layout checks also pass at 960×620 and 1130×620 with
the updated SDK 1.1 highlight.
They cover example loading and simulated host results, unsaved-edit protection,
and preservation of the current project on a host error. Actual C# execution is
covered separately by the native SDK test, not by the browser host mock.

Browser checks use the repository's Playwright configuration. During this
validation an ignored `.tools/sdk-playwright.config.ts` overrides the preview
port to 5189 because the usual port was already occupied. Its browser download
is also kept under `.tools`. No existing local server was stopped.

The Studio screenshots were inspected at 960×620 with both light and dark browser
preferences. Controls and output fit; Studio retains its existing dark appearance
under both preferences. Screenshots are ignored local validation artifacts.

## Limits

No native live-account run, Flash/Ruffle gameplay, MSI installation or release
publication was performed. The bot engine, updater, runtime, installer and release
workflow were not changed by this SDK work. Cached snapshots and synthetic tests
do not establish live gameplay correctness. Existing C# compiler warnings and the
frontend's large-chunk warning remain.

See [review findings](../sdk-review.md) for the existing lifecycle and
configuration-coupling limitations retained by this additive update.
