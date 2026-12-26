# Account navigation and action feedback

Home now contains Release Notes, Account, Bot Repository, Releases and Calendar,
in that order. Account owns saved-character creation, credential editing,
deletion and account selection. Bots contains Legionnaire, which selects existing
saved characters for up to four supporters. It has no credential forms or account
deletion/selection actions. Both workspaces share the existing four-card Flash
preview gallery and native storage; no account or settings migration is needed.
Packet Logger, Packet Spammer and Packet Tamperer are under Tools and retain
their existing native action identifiers and session requirements.

The Vue Bits SwipeToast source supplied for this change is adapted to scoped CSS
and the existing Lucide icons and Motion dependencies. Home feedback uses the same component. Success notifications have
a four-second countdown; hovering, focusing, dragging or hiding the document
pauses it. Errors do not auto-expire. Swipe, close and Escape dismiss feedback;
replacing a notification cancels its pending timers and ignores stale animation
completion. The reported game viewport reserves visible notification space so
native ActiveX clients cannot cover or intercept the toast.

Validation completed:

- `npm run build` and `npm test` in `desktop-ui`: passed (27 unit checks).
- `npm run test:ui` against the production build: passed (70 browser checks).
  Synthetic fixtures cover account/support action separation, shared saved
  characters, persistence, four cards per row, preview paging and clipping,
  packet action dispatch, repository navigation, toast dismissal, countdown
  pause, replacement during swipe and viewport reservation. Screenshots were
  inspected at 960×620 with dark and light system preferences.
- `exodus.ps1 build` in Debug and Release, using isolated repository-local
  output directories: passed.
- ModernUiProtocol, Legionnaire and ClientSessionIsolation in Debug: passed.
- ModernUiProtocol, Legionnaire, ClientSessionIsolation,
  LegacyGbotCompatibility (`app/Bot`), UpdateService, StartupDiagnostics,
  UpdaterMerge and FlashActivation in Release: passed. An initial isolation run
  hit the existing packet-spammer timing timeout during parallel validation;
  the final rebuilt Release suite passed unchanged.
- `git diff --check`: passed.
- The initial canonical installer build completed using the existing fallback
  after WiX ICE validation returned 204. A later local rebuild returned exit 1
  after that fallback; the tagged Windows workflow builds the final installer
  independently before publication.

Tests use synthetic accounts and repository-controlled bot data. The running
client was left untouched. Authenticated gameplay and an actual MSI installation
were not exercised. Character preview rendering keeps the existing runtime SWF;
this change does not modify ActionScript.
