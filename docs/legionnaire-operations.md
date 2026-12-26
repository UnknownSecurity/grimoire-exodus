# Legionnaire combat, travel and recovery

Save and edit characters in **Home → Account**, below Release Notes.
**Bots → Legionnaire** selects those saved characters for support and keeps
account creation, editing, deletion and account selection on the Account page.
Both pages retain Flash character previews; existing saved accounts and support
settings use the same storage without migration.

Enabled supporters assist the master's live monster instance in its server,
room ID, map and cell. The synchronous `UseSupportSkills` bridge chooses one
available class skill (indices 1–4) with a rotating starting point, checks the
normal cooldown/mana/lock rules, then maintains auto attack. Missing targets,
loading and death prevent skill use. GBot skill settings remain independent.

The experimental Fresh join retries option is saved with support settings.
Travel first requests the exact destination. Failed travel retries after ten
seconds through Yulgar, waits for that join to finish, then uses GoTo for the
master's actual username. If it is unavailable, the exact map is requested.
When GoTo fails while already in the configured Yulgar room, the adjacent room
number is used for the next reset, ensuring a fresh join. The supporter stays
after the correct room and cell are confirmed. Cell mismatches get Jump attempts
before fresh retries. Direct retries also remain bounded when the experiment is
off. Access restrictions cannot be bypassed by this behavior.

A GoTo arrival at Enter clears the join delay and tries Jump to the master's
cell immediately. Cell-attempt counts are separate from room joins; repeated
unreachable cells cannot reset the overall retry budget indefinitely.

An individual summon button beside each assigned supporter's reload control selects
only that enabled, online supporter. Bulk summon uses the same eligibility
checks. Paused, dead, restarting, failed-recovery and bot-running clients are
excluded. Commands still require a logged-in master.

Map loading lasting 45 seconds, a faulted bridge, failed travel, or an initial
bootstrap/login exceeding three minutes can recreate only the support client.
Its role and summon intent survive; the fresh client logs into the master's
server using the existing vault path. Automatic recovery is limited to two
attempts per ten minutes. Exhaustion reports RECOVERY FAILED; the account's
confirmed reload action resets the budget and retries. Paused supporters and
running bots are not restarted. Ordinary disconnects remain OFFLINE for review.

The existing reversible world hiding, animation suppression and 15 FPS cap are
retained. Support uses a silent world-visibility option so the legacy Lag Killer
warning does not open a blocking modal inside a locked worker. Idle supporters
drop to 5 FPS; combat and loading return to 15 FPS,
bounded by the original frame-rate preference. Pausing restores normal rendering
and preferences, including after loading completes. Repeated idle cancellation
calls and connection polling while all supporters are paused are avoided. These
changes reduce scheduled work; real-world CPU or crowded-room gains have not
been measured.

Pausing during bootstrap or login now cancels the pending open request as well
as credential submission. Resuming recreates that unfinished supporter without
spending its automatic failure-recovery budget. An already connected supporter
keeps its session. Both individual and global resume clear stale loading
deadlines, travel delays and server-connect cooldowns.

Controlled supporters are exempt from the general inactive-client FPS cap while
logging in; their reversible support cap takes over once the map is ready.
Paused supporters and supporters owned by a running bot are excluded from the
support connection-polling list (the independently active/master client can
still be polled). A running bot owns loading and travel before support attempts
recovery. A changed destination map, cell or room instance clears the previous
travel cooldown immediately.

These lifecycle regressions are covered by `Test-Legionnaire.ps1`, using synthetic
sessions without credentials, external bots or authenticated gameplay. The
changes are on the desktop host; the ActionScript contract and runtime SWF do
not require changes.

Validation uses synthetic sessions and a compiled ActionScript fixture on both
ActiveX and Ruffle. It covers skill selection and ordering, defeated targets,
room mismatch, fresh retry cycles, stopping after arrival, isolated loading
recovery, bounded retries, frame-rate restoration and individual summon.
Account and Legionnaire browser checks cover 960×620, theme preferences and saved retry settings.
Authenticated gameplay and real inaccessible/stuck maps are not automated.

Checks completed: frontend build, 27 frontend unit checks and 63 browser checks;
Debug/Release builds; Legionnaire, ClientSessionIsolation, ModernUiProtocol,
LegacyGbotCompatibility (`app/Bot`), UpdateService, StartupDiagnostics,
UpdaterMerge, FlashActivation, HotStatePolling, BootstrapReadiness, AsyncGameUi
and HotStateBridge in Release. The compiled skill fixture also passed in Debug
on ActiveX and Ruffle, including temporary cooldown overrides and the global
cooldown. The runtime SWF was rebuilt and its build pin updated. Screenshots were
reviewed at 960×620. MSI installation and live gameplay remain untested; the local
installer uses the existing ICE-validation fallback when WiX exits with 204.
