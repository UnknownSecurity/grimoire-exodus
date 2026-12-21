# Development roadmap research

Research baseline: `646e572e`, Grimoire Exodus 1.8.0. Research only; no application, configuration, dependency, bot-format, or workflow implementation changes.

## Recommendation

Protect legacy GBot behavior first, improve bot-file reliability second, then add library and editor conveniences. Continue the existing session-based architecture and incremental Vue migration. A new bot format, complete rewrite, or immediate renderer replacement would add substantially more compatibility risk than the next useful features require.

This is an architecture-level review across the repository, with focused source inspection of the execution, serialization, session, UI, runtime, persistence, delivery, and support boundaries. It is not a line-by-line correctness audit of every command or a guarantee that every historical bot runs against the current live game.

## Evidence and scope

Reviewed the Graphify architecture, current source and tests, existing research and release documents, the desktop shell's accessible Home surface, desktop frontend, ActionScript bridge, updater, Windows installer, Linux packaging, website, Worker, shared contracts, and CI. Existing planning documents were treated as historical proposals until checked against source and implementation addenda.

The running Debug application was left untouched. Home inspection used the Windows accessibility tree; no settings, account actions, bot execution, or application restart was performed. The screenshot capture did not reliably isolate the target surface, so visual layout conclusions are excluded. Private bot directories, account storage, and application logs outside the repository were not examined.

### Graphify readiness

- Graphify `0.9.130` is available on PATH.
- `graphify reflect --if-stale` and the generated lessons document work.
- `graphify update .` refreshed the graph from the current checkout, replacing the graph previously attributed to `3ff92595`.
- Initial source refresh: **6,577 nodes, 15,548 edges, 371 communities**. After adding this report, the graph contains **6,591 nodes, 15,598 edges, 372 communities**. Structural validation found unique node IDs and **zero dangling edge endpoints** in both snapshots.
- `query`, `explain`, `def`, `outline`, `tests`, and `path` returned usable results. `graphify def BotJson.CreateSettings` resolves to the actual source definition. A file-qualified path between `ClientSession` and `Bot` resolves through an extracted reference.
- Unqualified names can collide with documentation headings. Use `path/to/file.cs::Symbol` when Graphify reports ambiguity.
- Approximately 10% of edges are inferred. A path through a planning document is navigation evidence, not proof of a runtime dependency; confirm important results in source.
- The graph reports 71 unclassified files, including 19 ActionScript files, RESX, and binaries. ActionScript entry points and callback registration were inspected directly. Forty code-classified inputs yielded no symbols, including project metadata; inspect build/project files directly as needed.
- Existing community labels were partly reused; they are navigation aids rather than verified subsystem boundaries. No remote semantic extraction or label generation was requested.
- Graphify Git hooks and its merge driver are not installed. Manual commands already work, and `AGENTS.md` already specifies the workflow. Existing Husky hooks were left unchanged.

Routine navigation:

```powershell
graphify reflect --if-stale
graphify query "<question>" --depth 1 --budget 2000
graphify explain "app/Grimoire.Clients/ClientSession.cs::ClientSession"
graphify def "BotJson.CreateSettings"
graphify tests "Bot"
# After source or repository documentation changes:
graphify update .
```

`update` runs without an LLM. In this checkout it also extracted this report's headings and local links, verified with a file-seeded query. Its generic completion message still advises separate semantic extraction for document changes. Heading/link navigation is available; deeper semantic document coverage should not be assumed. Read the report itself for its conclusions.

## Current product and architecture

| Area | What exists now | Implication for future work |
| --- | --- | --- |
| Application and native UI | Non-SDK .NET Framework 4.8 WinForms project, x86-compatible Flash hosting, native tools, legacy Home | Preserve the native host and branded/internal assembly distinction. |
| Sessions | `ClientSession`, manager, ambient context, per-session game/options/document state | Multi-client groundwork is implemented, not a future feature. Harden ownership before adding aggregate actions. |
| Bot execution | Per-session `Bot`, run-owned cancellation, lifecycle serialization, command interface, nested bot loading | Extend execution services behind existing command contracts. |
| Serialization | Central `BotJson` settings and allowlisted binder, legacy assembly resolution, ordered polymorphic commands | Keep C# authoritative for load/save; frontend DTOs must not replace GBot serialization. |
| Game and packets | C# game facades/models, session-owned dispatchers with indexed handlers, AS3 callback bridge | Changes cross multiple languages and runtime artifacts; dictionary-based packet dispatch already exists. |
| Renderers | Default ActiveX Flash and experimental Ruffle/WebView2 behind synchronous `IFlashBridge` | Ruffle is already implemented; parity and reliability are the remaining research questions. |
| Modern shell | Vue/TypeScript/Vite, Pinia snapshots, versioned allowlisted JSON transport, native adapters | Incremental migration is underway. Full Bot Manager editing is not exposed in the current protocol. |
| Bot discovery | Searchable Quick Load selector and background discovery machinery | Improve preview, organization, and refresh behavior rather than proposing search as new. |
| Persistence and support | `AppPaths`, preferences, vault, startup recovery, Doctor, sanitized support reports | Build on existing services. Diagnostics and recovery already exist. |
| Plugins | In-process assembly loading and lifecycle callbacks | Session behavior and explicit activation deserve work; callback unload does not unload the assembly. |
| Delivery | Build CLI, verified runtimes, WiX MSI, portable updater with rollback, tagged Linux AppImage | Packaging already exists. Expand validation instead of creating a parallel delivery path. |
| Website and Worker | Separate Nuxt site and bounded issue-relay API with tests | Keep desktop and website deployments independent; test the relay without creating live issues. |
| Shared contracts | Existing GBot contract and synthetic fixtures | Expand fixtures additively; mobile implementation stays in its separate repository. |

Key evidence: [project](../app/Grimoire.csproj), [startup](../app/Grimoire/Program.cs), [sessions](../app/Grimoire.Clients/ClientSession.cs), [ambient context](../app/Grimoire.Clients/ClientSessionContext.cs), [game state](../app/Grimoire.Game/GameSessionState.cs), [bot lifecycle](../app/Grimoire.Botting/Bot.cs), [packet dispatch](../app/Grimoire.Networking/Proxy.cs), [AS3 callbacks](../game-client/AS3/grimoire/Externalizer.as), [modern protocol](../app/Grimoire.UI.Modern/ModernUiProtocol.cs), [frontend bridge](../desktop-ui/src/bridge.ts), [Linux packaging](../linux/README.md), [Worker](../website/worker/src/index.mjs).

### Findings that affect priority

1. **Compatibility checks arrive too late in CI.** The desktop workflow runs on version tags. The website workflow runs for relevant pushes to `main`; neither provides a pull-request desktop compatibility gate. Several valuable isolation tests exist but are not in the tagged smoke-test list. See [release workflow](../.github/workflows/tagged-build.yml) and [website workflow](../.github/workflows/deploy-pages.yml).
2. **The GBot test proves less than full semantic compatibility.** It checks old assembly metadata, missing collection defaults, loading, command count, type, and order. Its corpus loop does not compare every command property after saving and reloading. Successful serialization also does not prove gameplay behavior. See [compatibility smoke source](../tests/LegacyGbotCompatibilitySmoke.cs).
3. **File operations are spread across UI and commands.** `BotManager.LoadBotFromFile` enforces a 32 MB limit, while `CmdLoadBot` reads a nested file without that same explicit bound. Both use `BotJson`, but the nested path explicitly requests `DefaultValueHandling.Include`; consolidate carefully rather than silently making defaults identical. Bot Manager saves with `File.WriteAllText`, while an atomic-write helper already exists for line-oriented configuration. Interrupted-save data loss is a risk to test, not a failure reproduced in this research. See [Bot Manager](../app/Grimoire.UI/BotManager.cs), [nested loading](../app/Grimoire.Botting.Commands.Misc/CmdLoadBot.cs), [atomic helper](../app/Grimoire.Utils/AtomicFile.cs).
4. **Cancellation ownership exists, but some command waits remain uninterruptible.** `Bot` checks its run token around command execution; `CmdDelay` and `BotUtilities.WaitUntil` contain delays without that token. A long command can therefore delay stop completion. Preserve successful-run timing while adding interruptible waits. See [delay](../app/Grimoire.Botting.Commands.Misc/CmdDelay.cs), [wait utilities](../app/Grimoire.Botting/BotUtilities.cs).
5. **Displayed log size and queued log size are different limits.** `BoundedTextBuffer` trims the textbox and batches drains, but its producer queue has no explicit byte/item limit. Backlog growth under a blocked UI deserves a synthetic stress test and an overflow policy. General logs also remain a singleton, making session labeling useful. See [buffer](../app/Grimoire.Utils/BoundedTextBuffer.cs) and [logs](../app/Grimoire.UI/LogForm.cs).
6. **Large orchestration surfaces make broad UI changes risky.** Bot Manager has 9,255 source lines; Root has 3,743 plus multi-client and modern-shell partials of 1,551 and 1,190 lines. These include UI construction, so line counts alone do not prove poor behavior. They do show why file/document/execution services should be extracted in small verified steps. The Vue `App.vue` also has 1,238 lines; avoid reproducing the same concentration there.
7. **Session isolation has useful tests but still needs live soak evidence.** Ambient context falls back to the selected session when no explicit context is present. Existing async ownership tests pass; new timers, tools, callbacks, and deferred actions must still capture their intended session. The multi-client plan explicitly lists remaining tool/log binding and long-duration testing work. See [implementation addendum](desktop-multi-client-research-plan.md).
8. **Renderer work has a constrained threading boundary.** Ruffle uses synchronous adapters over WebView2, including message-pump waits. Microsoft documents UI-thread affinity and reentrancy constraints for WebView2. This supports a measured parity/latency programme, not moving WebView2 calls to arbitrary worker threads or changing `IFlashBridge` semantics in place. [Microsoft threading guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/threading-model).
9. **Existing plans need status reconciliation.** The UI migration document still opens with “planning only,” while modern-shell source and protocol tests are present. The older multi-client analysis describes a former single-session architecture, then records implemented session isolation in its addendum. New work should distinguish implemented, experimental, and unvalidated capabilities.

## Proposed roadmap

Order is by dependency and compatibility risk, not a release promise. Effort is relative: **S** is a focused change; **M** spans several components; **L** needs staged work and manual qualification. No calendar estimate is justified before designing individual slices.

| Order | Candidate | User outcome | Scope and completion gate | Effort / GBot risk |
| --- | --- | --- | --- | --- |
| 1 | Compatibility CI and fixture expansion | Changes are checked before reaching users | Add PR/push validation for Debug/Release, existing isolation tests, frontend type/build checks, and Worker tests. Extend synthetic fixtures to compare all serialized property values and defaults; fail explicitly when a command lacks coverage. Keep tag/release publication separate. | M / low; protects all later work |
| 2 | Shared bot-file service and reliable saves | Clear load errors and protection against interrupted saves | Route normal/nested loads and saves through a tested C# service with explicit per-path default policies. Reuse/extend atomic-file behavior. Verify that failed load/save leaves the prior file and document intact; loading never starts execution. | M / medium |
| 3 | Read-only bot preflight | Understand likely problems before pressing Start | Report missing label targets, invalid literal values, missing nested files, and unsupported commands without executing anything. Dynamic variables produce “cannot determine” warnings. Keep legacy-valid bots usable and avoid guessing network/game outcomes. | M / low if advisory |
| 4 | Stop reliability and bounded diagnostics | Predictable Stop and responsive UI | Propagate run/session cancellation behind existing interfaces; cover long delay, pause/resume, nested loads, restart, and close races. Add bounded pending logs and visible dropped-message counts. Capture a baseline before setting stop/latency budgets. | M–L / medium to high |
| 5 | Bot library improvements | Faster selection and fewer accidental loads | Add read-only metadata/command previews, favorites, recents, stale-path handling, and refresh status to the existing selector. Store organization metadata under `AppPaths`, outside `.gbot`; keep caches bounded and preserve local-only paths. | M / low |
| 6 | Editor undo/redo and document safety | Recover accidental edits and understand unsaved work | Introduce per-session edit history around `BotDocumentState`; group list edits into transactions and define behavior while a bot runs. Cover session switching, failed save, copy/paste, nested load, and undo ordering. No new serialized command identities. | L / medium |
| 7 | Client-specific tool pinning and health view | Know which client a tool controls | Extend explicit pinning/captured targets to remaining tools and logs. Add bounded per-session health indicators, disconnected/faulted states, and memory/handle guidance. Verify switching and closing clients cannot redirect an outstanding action. | M / medium |
| 8 | Modern UI parity and accessibility | Consistent keyboard, focus, scaling, and failure feedback | Extract smaller Vue components and C# application services. Maintain a legacy/modern feature matrix, transport contract tests, protocol/version checks, stale-event handling, keyboard tests, high-DPI checks, and native viewport restore tests. Migrate low-risk panels before the editor. | L / medium; editor migration higher |
| 9 | Renderer parity and reproducible SWF tooling | Clear engine support and reproducible bridge changes | Create a capability matrix for Flash/Ruffle; run deterministic fake-host tests plus opt-in live checks. Document the desktop SWF authoring toolchain and artifact provenance. Gate AS3 changes on rebuilding the desktop SWF and synchronized callback checks. Keep Flash default until evidence supports another choice. | L / high |
| 10 | Review-only workspace recovery | Recover work after a crash without unintended gameplay | Add per-session document recovery summaries, engine choice, and unsaved edit snapshots in local application storage. Require explicit review before loading; never auto-login or auto-start bots. Define retention and deletion for application-owned recovery data. | M–L / medium |
| 11 | Release confidence and platform qualification | Fewer installation and update surprises | Reproduce WiX ICE validation in a suitable environment; test fresh install/upgrade/downgrade and writable-data behavior. Expand Linux distribution and clean-prefix tests. Add dependency/toolchain maintenance and support-report preview coverage. | M–L / low to medium |
| 12 | Plugin lifecycle and framework migration research | Clear extension behavior and sustainable maintenance | Make selection/activation explicit and document session ownership and restart requirements. Separately spike SDK-style/PackageReference migration while retaining net48, x86, internal assembly identity, resources, COM manifest, and output parity. Modern .NET follows only after dependency and interop proof. | L / high for plugin/runtime changes |

Microsoft supports considering SDK-style project conversion separately from the runtime port; Windows Forms on modern .NET remains Windows-specific. That makes a small build-system experiment a better eventual starting point than promising cross-platform behavior from a framework upgrade. [Microsoft migration overview](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/migration/).

### Suggested delivery sequence

1. **Compatibility foundation:** item 1, then item 2. Deliver stronger regression evidence before touching execution semantics.
2. **Immediate usability:** item 3 and a small item-5 slice: preview plus recents. These can leave all commands and `.gbot` files unchanged.
3. **Runtime confidence:** item 4, then item 7. Establish measurements and session ownership before broader UI features.
4. **Incremental presentation:** items 6 and 8 in separate steps; keep the legacy editor available throughout.
5. **Qualified experiments:** items 9–12, each with independent acceptance and rollback decisions. Platform qualification can proceed earlier when release needs justify it.

The recommended first implementation task is **PR compatibility validation plus semantic GBot fixtures**. It can establish objective safety criteria without changing application behavior.

### Defer until there is stronger evidence

- A replacement GBot schema or automatic conversion of existing files.
- A complete Vue editor rewrite in one change.
- Ruffle as the default merely because startup progress works.
- Split-screen, coordinated cross-client commands, or raising default client limits before resource/input soak tests.
- Cloud bot/account synchronization, a plugin marketplace, or unattended crash restart.
- Replacing synchronous bridge contracts or moving the process to x64 while it still depends on the 32-bit ActiveX runtime.
- Treating Linux packaging as proof that every desktop feature is native or equally supported there.

## Legacy GBot preservation plan

### Invariants

- Preserve `Grimoire.Botting.Configuration`, the internal `Grimoire` assembly identity, command namespaces/type names, property meanings, command order, and existing missing-field defaults.
- Preserve `BotJson.CreateSettings()` and its allowlisted binder on every load, save, clone, nested-load, and editing path. Do not introduce frontend-controlled .NET type resolution.
- Keep new library/editor/recovery state outside the serialized bot contract where possible. Any serialized addition must be optional with an explicitly tested default.
- Keep the existing `IBotCommand` execution contract and synchronous game bridge stable. New session-aware services should sit behind the legacy facades.
- Treat unsupported commands as inspectable data only; do not instantiate arbitrary types to make a preview work. Do not silently drop unsupported entries and export a different bot.
- Separate load from run. Recovery, preview, validation, and inspection must not trigger gameplay.

### Regression gates for an implementation

| Change | Required proof |
| --- | --- |
| Serialization/file service | Old metadata resolves; missing/default/null fields retain established behavior; all serializable property values, concrete types, and ordering survive round trips; invalid files leave current document/file intact. |
| Command/runtime | Synthetic commands cover normal completion, pause/resume, stop during waits, nested load/return, and restart; successful behavior/timing remains equivalent where cancellation is not requested. |
| Session/UI | Two bot engines retain ownership across awaits and active-client switching; editing/undo/actions cannot affect another session; close/dispose cancels only the owner. |
| AS3/renderer | C#/AS3 callbacks and return shapes stay synchronized; rebuilt SWF and its pin agree; test the artifact actually shipped, not source alone; check both engines separately. |
| Delivery/recovery | Required payload remains complete; updater rollback and user-file preservation pass; recovery opens a stopped document for review. |

Fixtures should cover every supported concrete command and representative nested/generic data, optional defaults, labels/branches, variables, nested bot loading, equipment sets, and invalid/disallowed metadata. Compare semantic JSON values rather than textual formatting or metadata version strings. Maintain explicit exclusions for nondeterministic runtime-only data. Do not make historical unknown fields appear supported simply because JSON parsing ignores them.

Before each feature, record the fixture and behavioral baseline; after the change, run the same suite. A pass must mean no unexplained semantic difference. New commands need their own tests without changing existing type identities.

## Validation performed

Earlier setup on the same source revision established Debug/Release builds, the MSI, Vue build, website generation/type check, Worker dry-run packaging, and seven Worker tests. Those are earlier observations, not rerun results from this research. The MSI required the existing fallback that suppresses unavailable ICE validation; formal installer validation remains open. The earlier npm installation also reported a critical Vite advisory; dependency changes should be handled separately after verifying the current advisory and candidate versions.

The following were rerun during this research against the Release output, leaving the running Debug client alone:

```powershell
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Release -BotDirectory .\app\Bot
.\tests\Test-ClientSessionIsolation.ps1 -Configuration Release
.\tests\Test-MultiClientBotIsolation.ps1 -Configuration Release
.\tests\Test-ModernUiProtocol.ps1 -Configuration Release
.\tests\Test-ClientLimit.ps1 -Configuration Release
.\tests\Test-RenderingProfiles.ps1 -Configuration Release
```

All six passed. Some smoke-test fake bridges emit unused-event compiler warnings. The compatibility test used only repository-controlled fixtures and bots; no private filenames or quantities are recorded here. Rendering initialization reported AQW download progress, which does not establish login, combat, or full renderer parity.

Not validated: real-account gameplay, exhaustive historical GBots, long-duration multi-client runs, every native tool window, full modern/legacy visual and accessibility parity, a rebuilt ActionScript artifact, Linux execution on this machine, or installer ICE checks. These are explicit qualification tasks, not assumed successes.

Research outputs are this document and refreshed Graphify-generated files. No product implementation was changed, no release was published, and no running client was stopped or reconfigured.
