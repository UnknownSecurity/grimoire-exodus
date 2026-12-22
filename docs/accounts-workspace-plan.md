# Unified Accounts workspace plan

## User workflow

Home navigation becomes News, Accounts, Releases, Calendar. Remove Account Locker
from News and remove the top-level Legionnaire entry. Accounts is the single
Modern UI surface for saving credentials, choosing the account to use, and
selecting background supporters. Saved account count has no new limit. Background
support remains capped at four, excluding the master and accounts in other use.

Every saved account has a character-page card, including the master and accounts
not assigned to support. Keep four tall cards in a row, with pages of four cards
for larger libraries. The four native Flash previews belong to the currently
visible account cards, independently of the four background support assignments.

Each card shows character name/class, current role and runtime status, Use account,
a Support toggle, and confirmed Delete account. Add account opens a form on this
page. Support controls retain enabled state, Auto Follow / When Requested,
Yulgar room, Summon supporters and Return to Yulgar.

## State and migration

AccountVault remains the only credential store. Existing accounts appear without
copying, re-entering, or re-encrypting passwords. Existing supporter account IDs,
enabled states, support type and room continue to load from existing settings.
Saving an account alone must not start it as a supporter. Explicit Support selects
up to four; selection works before master login. Display the master separately.

Use account activates a matching regular client; a background supporter can be
promoted to a regular client without logging it in again. Clear its supporter
assignment before making it master. A newly selected account reuses an empty
client or opens a separate client within the existing client safety limit. Never
stop a bot, log out an unrelated account, or close a client implicitly. When the
master changes, clear pending summons and let supporters return to Yulgar until
requested (Auto Follow continues against the new master).

Deleting credentials is separate from removing Support. Require confirmation;
reject deletion for a live client or selected supporter until the user explicitly
releases it. Keep safe structured errors without exposing credential data.

## Navigation and preview lifecycle

Accounts uses a full-page workspace under Home, retaining Home's sidebar and active
Home navigation state. Keep legacy native APIs compatible. Account preview requests
select only saved account IDs and bounded viewport indices, never URLs or Flash
variables supplied by the page. Pause/hide native previews for dialogs; dispose
previews when changing accounts/pages or leaving Accounts. Preserve the verified
visible-host-first ActiveX initialization and pixel-rendering regression test.

## Implementation and verification

1. Add native account state/use/delete/support actions and preserve storage formats.
2. Decouple preview account identity from supporter slot identity.
3. Build Accounts cards and the add form; update Home navigation and remove News's locker.
4. Add regression coverage for all-account previews, account selection/promotion,
   the four-supporter limit, migration, pre-login selection, and navigation.
5. Build the Vue bundle and an isolated Debug client. Run Accounts UI tests at
   960x620 in both system color preferences, native Legionnaire/session/protocol
   checks, native preview pixel checks, and diff/privacy review. Update Graphify.

Running user instances stay untouched. Do not read the local vault, user logs or
private bots from tools; tests use synthetic metadata and official public previews.

## Implemented result

The unified Accounts workspace follows this plan. Existing account-vault and
support-settings formats are unchanged. The previous internal support actions
and legacy Home account adapters remain compatible; the Modern UI uses
`accounts.*` actions and the Accounts workspace. Account previews are validated
against saved account IDs independently of support selection. Native previews
pause before dialogs or page changes and retain visible-host-first activation.

Verification covers a library larger than four accounts, previews for the master
and non-support accounts, four supporters, role promotion without client disposal,
pre-login selection, settings migration, add/delete dialogs, Home navigation and
960x620 layouts. Tests use synthetic accounts and an official public character
preview; real credentials and existing user instances are not used for testing.

## Connection-state recovery

The support coordinator reconciles the active client, master and at most four
supporters against the existing session-owned `IsLoggedIn` Flash callback before
checking login guards. This recovers a live game when its login notification was
missed. Failed or unrecognized reads leave cached state intact. Explicit false
responses update disconnect state. Tests reproduce stale native login flags for a
connected master and supporter, then verify availability and that Summon sends a
join only through the supporter's bridge. No bridge contract or SWF source changes
are required.

## Accounts controls and preview refinement

1. Default global Support to off for new or malformed settings. Keep explicit
   saved choices. Enabling Support requires a dialog explaining that multi-client
   mode will also be enabled; validate acknowledgement in the native boundary and
   persist the existing multi-client preference before starting supporters.
2. Permit one master selection through Accounts. Hide Use account on other cards
   while a non-support client is assigned, and enforce the same rule natively.
3. Publish bounded server and map/room values from each owning live session. Show
   unavailable/offline states for saved accounts without a connected client.
4. Add Edit and Restart beside Delete. Edit keeps the account ID and support
   selection, rejects duplicate usernames, and preserves the password when blank.
   Never return a stored password to the page. Username corrections require the
   client to be closed; display-name/password corrections can be saved live.
   Restart is explicit, scoped to the selected session, and rejects a running bot.
5. Remove the Vue Bits card's default preview insets and retain the working native
   official viewer. Investigate character-only rendering, but omit it if equipment
   cannot render reliably. Validate native screenshots at narrow and wide sizes.
6. Reuse the public Releases operation and sanitized Markdown renderer on News,
   selecting the running version when present, with latest-release fallback and
   loading, empty, failure and retry states.
7. Validate synthetic vault edits, default/confirmation gates, native session
   isolation, scoped restart, live preview pixels, Accounts UI at 960x620 in both
   schemes, News release rendering, Debug build and diff checks. Build separately
   without altering the running application, then update Graphify.

Character-only feasibility was tested with an isolated host of the official
viewer. Removing its UI worked, but equipment imports did not render correctly.
That prototype is excluded from the deliverable, following the requested fallback.
The official viewer and main game bootstrap remain unchanged. Full-width native
viewports are preserved by removing the card component's default padding and the
preview's horizontal margin. Character-only mode remains deferred.

Validation of these controls includes Debug and Release builds; synthetic vault
edits with unchanged IDs, duplicate rejection and blank-password preservation;
the native Support confirmation gate, per-session locations and restart phases;
client isolation and Modern UI protocol checks; native Flash activation and public
character preview captures, including hidden-start/resume and wide viewports.
The UI suite passed all 30 Accounts/Home cases, followed by 10 focused Accounts
cases covering both global and card-level Support confirmation. Release legacy
GBot compatibility, update validation, startup recovery and portable merge tests
also passed. Real account logins were not automated and the running client stayed
untouched. The character-only experiment is not included in the final build.
