# Bot Manager V2 — 1.10.0 preview

## Behavior and implementation

Hold Ctrl continuously for 10 seconds while Grimoire has focus. Bot Manager V2
appears immediately below Bot Manager in the Bots sidebar. Unlocking is local to
the application session and is never saved in preferences. Releasing Ctrl,
leaving the page, or losing focus cancels an unfinished web unlock. The native
shell also observes Ctrl while a windowed game control owns keyboard focus.

The lazy-loaded Vue drawer uses Vue Flow 2.1.0 (`@xyflow/vue`), opens from the
sidebar edge, and uses a dark translucent panel with a 22px background blur.
The heading, Preview badge, and flow attribution are removed from the UI; the
document name and close action share one compact toolbar. It preserves the
underlying workspace route and remains nonmodal: the topbar, sidebar and footer
stay clickable and keyboard-accessible. Navigation asks before discarding
unapplied field edits. Escape and backdrop dismissal remain available. Only the
discard prompt traps focus. Native game surfaces use the
existing hidden-workspace behavior while the drawer is open; they are not
disposed. Start/stop keeps the drawer workspace active.

The flow shows the existing command sequence, with 60 commands per page. Node
positions are presentation state; moving nodes or manipulating the canvas does
not change execution order. Explicit move, duplicate, insert and remove actions
edit the existing command list. List rows display command property keys and
values, including zero/false/null and bounded nested summaries. Skills use a
dedicated set/rotation editor with quick slot insertion, Normal/Safe selection,
and named HP/MP conditions. New set names use the native bracketed uppercase
format; existing serialized skill fields and CLR metadata stay intact. Quests,
drops, boosts, items and pickup notifications retain compact list controls.
An advanced JSON view remains available. Settings and command parameters use
typed fields, retaining nested data and CLR type metadata.

Shell start/stop and load actions reuse the drawer's existing safeguards while
it is open. Legacy tools and workspace navigation close the drawer before
opening their existing action. Stop remains available even if an external run
starts while the drawer has unapplied edits.

The adapter extends existing C# files. No new C# backend file, command type,
engine, serializer, or GBot format was introduced. The native manager owns file
loading, saving and execution. Its existing save dialog body was exposed through
`ShowSaveBotDialog`, shared by both UIs. Edits require the active, controllable,
stopped client and compare a revision of the current native document before
applying. Deserialization continues through `BotJson.CreateSettings()` and its
existing safe binder. Applied edits affect the current document; Save GBot opens
the native picker to persist them. Opening the drawer never starts a bot.

## Checks completed

All paths and bot fixtures below are repository-controlled.

| Working directory | Command | Result |
| --- | --- | --- |
| Repository root | `.\exodus.ps1 build -Configuration Debug -OutputDirectory .\.tools\bot-manager-v2-refinement-debug` | Pass; current Vue artifacts verified against the isolated branded output |
| Repository root | `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot -OutputDirectory .\.tools\bot-manager-v2-refinement-debug` | Pass |
| Repository root | `.\tests\Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .\.tools\bot-manager-v2-refinement-debug` | Pass |
| `desktop-ui` | `npm run typecheck` | Pass |
| `desktop-ui` | `npm run build` | Pass; includes type checking |
| `desktop-ui` | `npm test` | 32 passed |
| `desktop-ui` | `$env:GRIMOIRE_UI_USE_BUILD='1'; npx playwright test` | 95 passed against the packaged assets |
| Repository root | `git diff --check` | Pass |
| Repository root | `graphify update .` | Completed; tracked generated graph output retained |

The protocol smoke test includes synthetic GBot edits and legacy safe-serializer
round trips. It checks command ordering, duplication, insertion defaults,
unrelated metadata/settings, collection metadata, rejection without mutation,
type restrictions, and session requirements.

Ten focused browser scenarios cover the hidden-key threshold and interrupted
holds, drawer layout at 960×620 under dark/light OS color settings, command
editing and insertion, collection/settings editing, stale-edit errors, running
locks, explicit run controls, unapplied-edit confirmation, focus restoration,
and clearing a removed session's document. They also exercise topbar/sidebar/
footer navigation, drawer blur and attribution removal, parameter summaries,
and safe-skill conditions with legacy bracketed set names and serialized flags.
The shell retains its existing dark
palette under both OS color settings. Rendered synthetic screenshots were
inspected; artifacts remain in the ignored tooling directory.

## Remaining live verification

The default Debug output was in use, so the canonical build refused to replace
it. The isolated build above was used for validation; the running client and
its output directory were left untouched.

No running Grimoire process was modified or stopped. Native Flash/Ruffle
keyboard focus, the real ActiveX surface stacking during drawer open/start/stop,
native file-picker interaction, and live-game execution were not manually
qualified. The browser tests use synthetic bridge responses, and the desktop
compatibility test validates loading and serialization rather than executing
the bot corpus. Installer/Release qualification and publishing are outside this
UI change.
