# Withdrawal points and seven-day retention

Contribution Points now reflect currently published listings. Withdrawing the current
published version immediately reverses its five publication points and all credited
upvote points in the same transaction. Withdrawing a draft, pending update or older
version does not remove credit from a different version that is still published.
The migration repairs the previous retained credit on already-unpublished listings.

Vote history is preserved until deletion. Removing an uncredited vote after withdrawal
does not deduct points twice. Republishing a new version restores five publication
points and any remaining active vote credits, without stacking publication bonuses.
Profiles show only published listings' received upvotes and the net point breakdown.

Drafts expire seven days after creation; editing does not extend that deadline.
Withdrawn submissions expire seven days after withdrawal; repeated withdrawal does
not extend the timer. Submission/publication clears expiry. Pending reviews, rejected
submissions and approved releases are outside this retention policy.

The UI explains retention on the upload and My submissions screens, shows the deletion
deadline, and explains point removal before withdrawing a published version. Expired
submissions are hidden from listings and cannot be edited, submitted or published.

Neon's hourly Function Trigger invokes `/internal/repository-retention`. The handler
checks the platform trigger delivery and the configured trigger name. App sessions do
not authorize this route. Public requests, including forged platform headers, must
be rejected by the deployed ingress. The job uses database time rather than a caller's
timestamp to decide eligibility.

Each sweep retires at most 100 expired drafts/withdrawals, excluding the current
release pointer. Metadata retirement and a private object-deletion journal commit
together. Empty listings/vote rows are removed; contribution audit events retain no
file contents or keys and may outlive a deleted listing. Pending/rejected/published
versions and other versions in the same listing are preserved.

Object deletion is bounded to generated repository GBot keys and runs with four
workers and timeouts. Storage failures leave a retryable journal entry; deleting an
already-missing file is safe. Cleanup is eligible at the seven-day deadline and runs
on the next hourly sweep. Storage outages/backlogs can delay physical file deletion.
The job runs in the cloud independently of desktop clients.

## Checks

- UI and backend `npm run build`: passed typecheck/build.
- UI `npm test`: 25 tests passed with the current workspace changes.
- Backend `node --import tsx --test tests/*.test.ts`: seven tests passed, including
  rejection of missing, mismatched and unrelated trigger deliveries before DB access.
- Repository Edge browser suite: 15 tests passed, including deletion deadlines,
  withdrawal confirmation and the existing authentication/submission/voting/profile flows.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  isolated build passed; no running application was stopped or modified.
- `Test-RepositoryAuthentication.ps1` and `Test-ModernUiProtocol.ps1` against that
  output: native safe-loading, authentication contract and bridge allowlist passed.

The isolated Neon retention test (`scripts/retention-e2e.ts`) covers repair of a prior
withdrawal and migration rerun, expiry, protected statuses, old-version cleanup without
deleting the current release, database retirement with a storage failure, real storage
retry/deletion, empty-listing cleanup, expiry blocking resurrection, repeated withdrawal
without deadline extension or double debit, and eligible credit on republication.
The voting regression suite checks concurrent voting/withdrawal under the revised policy.

The schedule is verified with an actual Neon delivery before restoring hourly cadence.
Production API checks use private synthetic fixtures. Test identities, objects and
the temporary branch are removed after validation. Browser layout is checked at
960x620 with both system theme preferences; the full game client and native dialogs
are not launched for these checks.
