# FAQ behavior audit

The FAQ describes current application behavior rather than a named release.
Its local catalogue is `desktop-ui/src/faqContent.ts`; the Modern UI surface is
`desktop-ui/src/components/HomeFaq.vue`. Answers stay hidden until a question is
selected. Autocomplete searches public questions, categories, keywords, answers,
and tutorial steps, and displays up to eight suggestions. It does not consult
accounts, bots, logs, or other private local data.

The top **View all questions** action opens the full catalogue as a responsive
grid of collapsed questions. Search filters every entry, rather than the
eight-suggestion limit used in the default view. Search and the return control
sit at the top and scroll away with the page. **Back to search** clears the
query and restores the centered default view.

## Source review

| Topics | Source and behavior checked |
| --- | --- |
| Startup, interface, shortcuts, stats, update channel | `desktop-ui/src/components/ModernSettings.vue`: saved settings, next-launch/restart behavior, shortcut capture and clear, separate FPS switches, general update controls |
| Account use, editing and deletion | `app/Grimoire.UI/Root.Accounts.cs`: activate assigned clients, username reservations, support and client removal guards; `app/Grimoire.Tools/AccountVault.cs`: blank edited passwords preserve protection for the current Windows user |
| User-managed and bundled bots | `app/Grimoire.Utils/AppPaths.cs`: separate writable bot directory and Community Bot payload; repository downloads and Home's folder action use the writable directory |
| Bot compatibility | `app/Grimoire.Botting/BotJson.cs`: supported polymorphic legacy types use the safe binder; invalid or unknown types are rejected |
| Bot edits and saves | `app/Grimoire.Botting/BotDocumentState.cs`, `desktop-ui/src/components/BotManagerV2.vue`, `app/Grimoire.UI/Root.ModernShell.cs`: applied document versus field drafts versus saved file, revision conflicts and running-bot edit guard |
| Execution and recovery settings | `app/Grimoire.Botting/Bot.cs`, `Configuration.cs`, `app/Grimoire.Botting.Commands.Combat/CmdKill.cs`: command/skill delays, relogin restarting at index zero, death restart setting, cancellation and stop cleanup |
| Legionnaire | `app/Grimoire.UI/Root.Legionnaire.cs`: four slots, master readiness, follow/requested modes, recall switching to requested mode, summon guards, bounded recovery; target matching remains per monster instance |
| Engines and rendering | `app/Grimoire.UI/Root.MultiClient.cs`, `ModernSettings.vue`: new-client engine choice, fallback, explicit active/inactive rendering policies; existing clients are not hot-switched |
| Footer process controls | `app/Grimoire.UI/Root.Footer.cs`, `app/Grimoire.Utils/ApplicationProcessTuner.cs`: associated WebView2 process scope, bounded boost and restoration, working-set reclamation and cooldown |
| Community repository | `app/Grimoire.UI/Root.Repository.cs`: compatible UTF-8 GBots, 4 MiB limit, digest and round-trip checks, no gameplay execution during validation, preserving existing download destinations |
| Repository sign-in | `app/Grimoire.Utils/RepositoryLoginStore.cs`, `Root.Repository.cs`: separate opt-in protected login, metadata rather than passwords sent to UI, forget action |
| Plugins | `desktop-ui/src/components/PluginManager.vue`, `app/Grimoire.Tools.Plugins/PluginStudio.cs`: client selection, browse versus load, drawer closure versus unload, simulation is not a security sandbox |
| Updates | `app/Grimoire.Utils/UpdateService.cs`: official packages, digest/payload verification, portable requirement for downgrades |
| Crash recovery and tray | `app/Grimoire.UI/Root.cs`: offered reload does not auto-start a bot, tray minimize keeps the app running, close confirmation remains separate |
| Reports and public feeds | `app/Grimoire.UI/GrimoireHomeBridge.cs`, `desktop-ui/src/components/HomeFeed.vue`, `HomeEventSummary.vue`: compatibility/report actions, official release/calendar sources, current/next event selection |

This was a source review, not testing against private accounts, user bot files,
or live authenticated gameplay. Linux-specific capability caveats remain in the
catalogue; shared Vue compilation is checked separately from Windows behavior.

## Validation

- `npm test` in `desktop-ui` covers catalogue integrity, release-independent
  wording, word-prefix and keyword search, ranking, empty input, and literal
  handling of markup.
- Browser checks exercise the centered 960×620 layout under light/dark system
  preferences, hidden default answers, capped suggestions, mouse and keyboard
  selection, focus, Escape/blur dismissal, clear/close, no-match feedback,
  general update guidance, tutorial steps and all three contact actions.
- Browse-all checks cover the complete catalogue, collapsed defaults, the
  two-column grid and scrolling header, live filtering, keyboard expansion of tutorial steps,
  empty results, clearing, and returning to autocomplete.
- Build the frontend with `npm run build`, then use
  `.\exodus.ps1 build -Configuration Debug -OutputDirectory app/bin/Debug-FaqGrid`
  for a separate Debug output. Existing running clients are left unchanged.
- Run `git diff --check` and `graphify update .` after final source changes.
