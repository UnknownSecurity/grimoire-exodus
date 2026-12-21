# Immediate deletion of private submissions

Owners can permanently delete their own draft or withdrawn submission from **My
submissions**, after confirming the selected version and uploaded file will be
removed. Other versions remain available. Pending, rejected and approved versions
must first be withdrawn; no role can use this endpoint to delete another owner's
submission. Existing seven-day automatic expiry remains enabled.

`DELETE /v1/repository/submissions/:id` locks the submission and listing, checks
ownership and status, and commits metadata retirement with the same durable object
deletion journal used by scheduled retention. The request then attempts to delete
only that version's generated storage key. Temporary storage failure leaves the
submission inaccessible and queues physical deletion for automatic retry. Deleting
an older version preserves the current release and its Contribution Points; ledger
entries can outlive an empty deleted listing without file metadata.

Verification for this change:

- Backend `npm run build` and seven unit tests passed.
- `scripts/deletion-e2e.ts` on disposable Neon branch `repository-delete-check`
  passed with actual managed authentication, PostgreSQL and private object storage.
  It covers owner-only deletion, repeat/preview denial, protected review/published
  statuses, staff cross-owner denial, current-version and point preservation,
  withdrawn and expired deletion, audit preservation and storage retry after a
  simulated failure. Synthetic identities/files and the test branch were removed.
- Deployed the updated production Neon Function and passed the native live smoke:
  register, upload, submit, withdraw, delete, verify empty listing and denied preview,
  logout, wrong-password rejection and login. The synthetic fixture was removed.
- Desktop `npm test`: 25 passed. `npm run build`: passed.
- Full Chromium UI suite: 33 passed using the repository browser cache, including
  delete visibility, confirmation cancellation, failure preservation and successful
  removal, plus existing 960x620 dark/light preference checks. The first invocation
  lacked the browser-cache setting and could not launch Chromium; the corrected
  invocation passed. These checks use a synthetic native host.
- Isolated Debug build and native repository smoke passed. Additional packaging and
  release validation is recorded in [the prerelease checks](v1.9.0-prerelease.md).

This refresh keeps version 1.9.0.0. Replacing the existing v1.9.0 packages does not
trigger a version increase for clients already running 1.9.0; use a manual download.
