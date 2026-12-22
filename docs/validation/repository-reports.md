# Bot reports and moderator resolution

Published catalog cards offer **Report** with broken/outdated, unsafe or other
reasons and a bounded description. The report captures the exact published version;
a stale catalog version is rejected. Reports and resolution do not change a bot's
publication, files, votes or Contribution Points. Existing uploads are preserved.

Moderators and administrators have a **Reports** view with search, reason/status
filters, cursor pagination and outcome history. They can inspect the reported GBot
using the existing structured preview and JSON view, then resolve or dismiss the
report with a note. Closing is atomic and cannot overwrite a prior outcome. The
record keeps the public version/title/author snapshot, reporter display name,
moderator display name, timestamps and note. Emails and authentication IDs are not
returned. If the owner later deletes an eligible version, the report audit survives
and the UI explains that its content is unavailable.

The backend adds migration `008_repository_reports.sql`, which creates only the
new reports table, indexes and its restricted privileges. It does not update or
delete existing bots, submissions, objects, votes or contribution records. Native
bridge actions use fixed authenticated routes; moderation authorization remains
on the server. Reporting is limited to five per account per rolling day, with one
open report per account/version, in addition to the existing request limiter.

## Verification

- Backend `npm run build` and `node --import tsx --test tests/*.test.ts`: passed;
  ten unit tests include Unicode length validation and permission rejection before
  any database work.
- `node --env-file=.env.reports-check --import tsx scripts/verify-report-migration.ts`:
  additive migration and rerun passed on a disposable Neon branch. Database-side
  fingerprints verified existing bot, submission, vote and contributor records were
  unchanged. No private filenames, account identities or quantities were reported.
- `scripts/reports-e2e.ts` used actual Neon Auth, PostgreSQL and private object
  storage on that branch. Tests cover published-version gating, validation,
  duplicate races, report quotas, moderator permissions, exact-version content,
  resolution races, immutable outcomes, escaped search, filters/pagination and
  preserved download/file/points. A synthetic old version was explicitly removed
  only within the test branch to check retained report history. Cleanup was scoped
  to reserved synthetic identities; the branch was removed afterward.
- The migration preservation script and rerun also passed on production before the
  updated Function was deployed. No production bot cleanup or retention sweep was
  run for this feature. A native live smoke registered a private synthetic fixture,
  verified staff-only report access and unpublished-report denial, exercised the
  existing upload/withdraw/delete flow on that fixture, then cleaned up its identity.
- Desktop `npm run build` and `npm test`: passed (25 unit tests). The isolated Edge
  Bot Repository suite passed all 19 checks at 960x620, including both system theme
  preferences. Report form and moderator screenshots were reviewed. The first new
  tests exposed ambiguous form labels and preview expectations; explicit accessible
  labels and the correct Commands tab selection resolved these checks.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-reports-debug`
  passed. Native RepositoryAuthentication, compiled ModernUiProtocolSmoke and
  LegacyGbotCompatibility with explicit `-BotDirectory ./app/Bot` passed. No running
  Grimoire process was modified or stopped. The full Test-ModernUiProtocol wrapper
  stopped at its existing status-bar icon source assertion in the current unrelated
  desktop work; the compiled protocol/allowlist tests passed separately.

The UI checks used an isolated development port and artifact directory. Browser
checks use a synthetic native host; the live native check uses the deployed Function
and only its own private fixture. Existing user uploads were not used as test targets.
The backend is deployed; desktop sources and packaged shell assets are prepared for
the next desktop package build. No release version or existing release was changed
for this feature. Other desktop work in this workspace remains in place.
