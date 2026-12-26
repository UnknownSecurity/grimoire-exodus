# Native Linux preview validation

The native target is separate from the Windows application. Historical Wine
packaging is excluded from official releases.
It uses native Electron and a self-contained .NET 10 backend, with the existing
pinned Ruffle runtime and SWF. Nothing in the Windows project is retargeted.

## Checks

```bash
npm ci --prefix linux-native
npm run setup:electron --prefix linux-native
npm run prepare:assets --prefix linux-native
npm test --prefix linux-native
npm run test:backend --prefix linux-native
npm run build:backend --prefix linux-native
npm run test:rpc --prefix linux-native
bash linux-native/tests/keyring-smoke.sh
xvfb-run -a linux-native/node_modules/.bin/electron linux-native --smoke-test
npm run pack:linux --prefix linux-native
```

The Node tests cover host/network boundaries, session revocation, account mutation
serialization, secret-free account responses, keyring fallback rejection, vault
corruption preservation, and bot/account client ownership. They also cover bounded
drop ingress, renderer admission cancellation, TCP packet ownership/pacing and
buyback form/redirect/free-confirmation fixtures. No real account-site request is
made by those fixtures.

Backend checks load only the repository-controlled `app/Bot` corpus and synthetic
`shared/` fixtures. They verify command fields survive native round trips, legacy
assembly aliases remain Windows-compatible, disallowed nested metadata is rejected,
and unsupported commands cannot start a partial run. Execution tests cover command
ordering, cancellation, pause/resume and superseded client rejection. Farming
simulations cover kill-for and safe skills, rest/boost/quest/drop workers,
configuration changes during a pending pickup, inventory transactions, relogin,
conditional boundaries and nested-bot returns. A coverage assertion requires an
explicit handler for every checked-in legacy command type. A separate real
backend-process test verifies cancellation across IPC and replacement runs.

Plugin checks compile and run the linked SDK, run the original Bot Run Monitor
self-test, exercise private storage, install and execute a portable DLL, validate
catalog paths, and reject Windows UI dependencies. Loading an assembly remains a
full-trust operation, even when it uses a collectible load context.

The graphical smoke check runs at 960×620 in a disposable profile. It clicks
**Open AQW**, waits for the real game-ready callback at 100%, checks a synchronous
game callback, exercises visible bot Start/Pause/Resume/Stop controls with a
synthetic delay bot, opens native plugin management and runs an SDK self-test.
No account login, farming operation or private bot is used.

Real Electron vault encryption/decryption was also checked with a disposable
D-Bus session, GNOME Keyring and synthetic credentials. A separate Electron launch
with `--password-store=basic` must reject account encryption. These fixtures never
open or migrate the user's existing keyring or Windows vault.

Windows regression checks also build Debug and Release into isolated output
directories, run the legacy GBot, updater, recovery, merge/rollback and Flash
activation smoke tests, and build the MSI. The MSI linked successfully; WiX ICE
validation was unavailable on the validation machine and the build used its
existing fallback. Native-exported synthetic GBots load in the Windows client.

## Remaining qualification

Authenticated AQW gameplay, live command/farming behavior, real disconnect recovery,
the account-site buyback adapter, KWallet integration, and an actual Arch
installation still need qualification. Building an Arch package is not an Arch
runtime test. Command-handler coverage and simulated farming do not establish
live parity. Windows-dependent plugins, account portrait previews, Legionnaire
and multi-client mode remain unavailable.

Tagged publication now gates the combined release on the native workflow as well
as Windows checks. Publication verifies package and metadata uploads against
local SHA-256 digests and sizes before removing retired AppImages and superseded
Linux asset filenames. `SHA256SUMS.txt` remains attached; the Windows build
manifest is generated and published only for prereleases. Assets display their
versioned filenames. Native Linux remains beta, while the
Windows release can be stable. Publication requires explicit release authorization.
