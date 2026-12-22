# Bot Repository submissions and moderation

The desktop login now offers opt-in Remember me. Its email/password pair is
protected for the current Windows user under AppPaths; the page receives email
and saved-password availability, never the stored password. Unchecking forgets
the saved login. Repository cookies and tokens remain transient. Downloads now
go directly to AppPaths.BotsDirectory (the user-managed Documents/Grimoire/Bot
folder), with integrity and safe-load checks, contained filenames, collision
preservation and Quick Load refresh. The upload picker remains unchanged.

This records the initial implementation. See [the repository refresh](bot-repository-refresh.md)
for current validation, filters, structured previews and the designated owner publication exception.

After signing in, the modern shell opens a full-page repository workspace. Discover
searches titles, descriptions and authors, with category filters and pagination.
My submissions shows private drafts, review state/notes and version history. New
versions do not replace the published release until a different moderator approves.
The registration note about avoiding in-game names remains unchanged.

Uploads use a native `.gbot` picker, bounded file reads and the existing safe GBot
serialization settings. The page receives no arbitrary filesystem access, API token,
cookie, DB credential or storage key. A sharing/license declaration is required.
Draft metadata can be edited; submitted snapshots are immutable. Authors can withdraw
submissions or upload a new version after a decision. Backend ownership and RBAC
checks authorize every operation independently of the displayed role.

Moderators receive a review queue and escaped JSON previews, warnings and required
decision notes. Approval binds the exact file digest and changes the release pointer
transactionally. Self-review is denied. Approval is a review decision, not a claim
that a bot has been executed or proven safe. Upvotes, karma and reports are not part
of this implementation.

Downloads require an approved current release, a native save dialog, safe GBot
deserialization and a digest check. Exact bytes are written through `AtomicFile`.
They never replace the active bot configuration or start a bot automatically.
Objects remain in Neon's private bucket; the backend mediates reads and writes.
The existing running client is not touched by validation.

## Validation

- `npm run build` and `npm test` in `desktop-ui`: passed build/typecheck and 18 tests.
- `desktop-ui/tests/ui/repository.spec.ts`: seven Edge browser tests passed, including
  960x620 layouts with dark/light system preferences, auth/privacy note, catalog search
  and category requests, native download dispatch, failure/retry, upload declaration,
  draft edit/submit, moderator preview/approval and disabled self-review.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed an isolated build.
- `tests/Test-RepositoryAuthentication.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed native safe-binder checks, exact-byte atomic replacement and auth validation.
- `tests/Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed all repository allowlisted actions and rejection of arbitrary actions.
- `tests/Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory app/Bot -OutputDirectory .tools/repository-auth-build`:
  passed using the repository-controlled payload.

Backend tests use synthetic fixtures on a disposable Neon branch for approval,
rejection, self-review denial, hash mismatch, cross-user isolation, concurrent
revision creation, search, version preservation and withdrawal. Production checks
use private fixtures only. The compiled native live probe additionally verifies
real authentication and repository HTTP calls; it does not instantiate the game UI.
Test identities, application rows and stored fixtures are removed afterward.

Browser layouts were visually inspected. Native picker/save dialogs and the full
WinForms application were not launched manually. The modern shell retains its dark
palette under both system theme preferences. Email delivery/recovery remains outside
this validation, as described in the authentication report.

Report support and moderator resolution are described in
[the reports validation record](repository-reports.md). Reporting leaves uploaded
bots and their publication intact; the moderation outcome is recorded separately.
