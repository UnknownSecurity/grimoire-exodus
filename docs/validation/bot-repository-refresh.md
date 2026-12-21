# Repository browsing, validation and previews

See [upvotes and Contribution Points](repository-contribution-points.md) for the
subsequent voting/profile implementation and verification.

The repository refresh adds category icon thumbnails, short Motion transitions,
Vue Bits Thought Line for validation operations and StatusMark for checked file
selection. Reduced-motion preferences disable movement and shimmer. No remote
thumbnail URLs from bot metadata are loaded. The native WinForms Bot Manager is
unchanged; this work applies to Bot Repository. The registration privacy note remains.

All list views now have search/category/sort controls, Previous/Next cursor navigation
and 12/24/48 items per page. My submissions also filters by status. Only one bounded
page is requested/rendered at a time. Cursors preserve Postgres microseconds and
UUID ties, avoiding deep offsets for new clients. Older numeric-page clients remain
bounded and supported. Browsing does not request full-table counts on every page.

The license dropdown is removed. The sharing declaration confirms authorship or
permission and absence of private data; it does not silently assign a license.
Existing license metadata is preserved and new uploads without one use `unspecified`.

Native checks use `BotJson.CreateSettings()` and its safe binder, bounded serialization,
reloading, command type/order preservation and equality of the serialized round trip.
Selection runs the check in a background operation. Before submission/publication the
bridge retrieves the stored immutable file, verifies its digest, tests the round trip
and only then requests the state change. Thought Line follows these requests, with a
failed state that blocks submission. Bots are never executed, so this does not prove
their behavior in the live game. Failed checks do not silently rewrite uploaded bytes.

The preview defaults to Overview: bot settings and skill/quest/drop summaries.
Commands presents an ordered sequence with human-readable names and settings, 30
commands per page. View JSON retains the original text. Strings render as text;
nested summaries and collections are bounded. Large sequences are not all inserted
into the DOM at once. Moderators retain decision notes and explicit approval/rejection.

An operator grant designates one owner administrator who may publish their own draft
or pending version after validation, without a separate review. A server-owned
capability is checked alongside role, suspension and ownership in the publication
transaction. A partial unique index permits only one designated identity. Other
administrators/moderators still need a separate reviewer. Grants and publication are
audited. New accounts cannot request this capability. The client refreshes the visible
permission when the repository account state is loaded again.

## Checks

- `npm run build` and `npm test` in `desktop-ui`: build/typecheck and 20 tests passed.
- `desktop-ui/tests/ui/repository.spec.ts`: ten Edge browser tests passed, including
  960x620 dark/light system preferences, auth/privacy note, catalog/filter requests,
  upload/metadata edits, structured/JSON preview, cursor reset/navigation, visible
  validation progress, failure blocking submit and the exceptional Publish bot button.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  isolated build passed, without modifying or stopping a running application.
- `tests/Test-RepositoryAuthentication.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  native safe loading/serialization, invalid types/values and exact-byte atomic saves.
- `tests/Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  allowlisted validate/publish actions and rejection of arbitrary methods.
- `tests/Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory app/Bot -OutputDirectory .tools/repository-auth-build`:
  repository-controlled GBot compatibility checks.

Backend build and five unit tests cover bounded filters, malformed cursors, precision
and structural GBot checks. Isolated Neon end-to-end tests cover approvals/rejections,
ownership, immutable versions, withdrawal, the direct-publication exception, no implicit
license, and cursor navigation across equal timestamps and concurrent new inserts.
Production tests use private synthetic submissions only. The compiled native live
probe exercises authentication, filtered listing and private submission operations.
Fixtures and the temporary branch are removed after verification.

Layouts are inspected in Edge; native picker/save dialogs and the full running game
client are not exercised manually. Email delivery/recovery remains outside this check.
