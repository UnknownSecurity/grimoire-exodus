# Repository upvotes and Contribution Points

The subsequent [withdrawal and retention update](repository-retention.md) changes
credit to apply only while published and adds automatic deletion after seven days.

Published bot cards show their upvote count and the current viewer's vote state.
Upvote toggles to Upvoted; clicking again removes it. Requests stay disabled while
pending, and failed requests preserve the last confirmed count/state. Counts belong
to the bot listing and survive new versions. Self-upvoting is disabled in the UI and
rejected by the backend for every role, including the designated owner administrator.

Contributor names open public profiles showing Contribution Points, current published
bot count, received active upvotes, and the point breakdown. The account name opens
the viewer's own profile. Public profile IDs are separate from authentication IDs.
Responses contain the public username and contribution statistics, without email,
password, token or private account details. The registration privacy note remains.

Scoring is versioned by its recorded event reasons:

- +5 points when a bot listing is first published, once per listing.
- +1 for each active received upvote; removal records a matching -1.
- Drafts, rejected submissions and subsequent versions earn no publication bonus.
- Withdrawal blocks new upvotes and keeps existing points/votes. Prior voters can
  still remove their votes through the API. Re-publication earns no repeat bonus.

Unique vote rows and source-event keys prevent duplicate awards. Transactions share
the bot lock with publication/withdrawal, and update the vote count, active vote and
contribution event/balance together. A fresh publication check follows lock acquisition.
The backend derives identity/ownership from the signed-in account and database. Client
counts, points and claimed voter identities do not control awards. Existing request
limits/suspension rules apply. Points do not grant permissions or certify bot behavior.

The Neon migration backfills public profiles and recognizes existing publications
once. Counter balances can be reconciled against the contribution event ledger.
Normal API writes append award/reversal events; synthetic test cleanup compensates
active fixture votes before removing fixture identities and rows.

## Verification

- `npm run build` in `desktop-ui` and `grimoire-backend`: build/typecheck passed.
- `npm test` in `desktop-ui`: 25 tests passed with the current workspace changes.
- `node --import tsx --test tests/*.test.ts` in the backend: five tests passed.
- Repository Edge suite: fourteen browser tests passed, including voting/removal,
  profiles at 960x620 with dark/light system preferences, failure recovery, pending
  duplicate clicks, administrator self-voting disabled, and existing repository flows.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  isolated Debug build; no running application modified or stopped.
- `tests/Test-RepositoryAuthentication.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  native safe serialization, profile contract and self-vote error handling.
- `tests/Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  new profile/upvote/unvote allowlist entries and arbitrary-method denial.

`scripts/votes-e2e.ts` tests a disposable Neon branch: prior-publication migration and
rerun, real Auth sessions, private-bot denial, server-side self-vote denial, duplicate
and concurrent requests, two contributors voting, version changes, removals/re-votes,
suspension, rejection, withdrawal and concurrent balance updates. Assertions compare
the materialized balance with the contribution event ledger. Production checks use
private synthetic submissions only. Fixtures and the temporary branch are removed.

Browser screenshots were inspected for clipping/overflow at the default size. The
native game UI and file dialogs were not launched; native HTTP checks use a compiled
console probe. No uploaded bot is executed as part of these tests.
