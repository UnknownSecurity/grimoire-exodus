# Linux native beta

Beta Electron + Vue + Ruffle host, retaining the separate preview package identity.
It runs a native Linux executable;
there is no Wine, Winetricks, ActiveX, WebView2, or Windows .NET runtime in this
target. A self-contained .NET 10 backend runs portable automation and SDK plugins.
The Windows application and its build remain separate.

## Current scope

The preview supports the Vue workspace, one Ruffle game client, synchronous
ActionScript callbacks, restricted game forwarding, GBot import/edit/export and
execution handlers for every checked-in legacy command type. **Engine** opens
native bot controls. Combat and safe skills, inventory/bank/shop actions,
conditions, equipment sets, nested bots, packets and account-site buyback now have
native adapters. Unknown command types and unsupported settings block execution.

Run-owned workers handle rest thresholds, boosts, quest completion/reacceptance,
drop pickup/rejection, relogin, AFK recovery, packet spam and configured game
options. Pause and Stop also govern these workers; stale runs cannot admit new
game effects. Network actions are bounded and paced. Nested GBots and equipment
sets must be explicitly imported into native storage. Buyback requires the
matching saved account and an unlocked keyring; only free confirmations are
submitted. Its account-site adapter has fixture coverage, not live qualification.
Historical no-op commands (`CmdBlank2`, `CmdBlank3`, `CmdFollow`) retain their
Windows behavior. Handler coverage does not establish live-game parity.

Saved-account add/edit/remove/use actions use the Linux desktop keyring. GNOME
libsecret or KWallet must be available and unlocked. The entire vault is encrypted,
with private file permissions. Plaintext keyring fallback is rejected, and a vault
that cannot be decrypted is preserved. Passwords never appear in account state.

Plugin Studio compiles C# 7.3 against the existing SDK 1.1 interfaces. Drafts,
diagnostics, Test, Run, Stop, DLL export and SDK export work through the native
backend. **DLLs** opens the explicit portable-plugin import/management dialog.
Installed plugins do not auto-run. SDK self-tests use a simulator; Run captures
one native client and its lifetime. Plugins have full user permissions; collectible
assembly unloading is not a security boundary. WinForms, ActiveX and plugins that
reference the Windows Grimoire assembly need a source port.

Legionnaire, account portrait previews and multi-client support remain pending.
Do not treat this preview as full Windows feature parity.

Credentials are not migrated from the Windows vault. The preview uses a separate
Linux application-data directory and never scans or imports a Wine prefix.
The Windows updater does not run here.

Use **Open AQW** in the preview's top navigation to open the game. The native
startup check clicks this same button and verifies AQW's login screen and a real
synchronous game callback. Authenticated gameplay has not been verified yet.

## Build on Linux

Use Node.js supported by the pinned Electron toolchain and the .NET 10 SDK on
Linux. Packages bundle the backend runtime; users do not need the SDK. From the
repository root:

```bash
npm ci --prefix linux-native
npm run setup:electron --prefix linux-native
npm run prepare:assets --prefix linux-native
npm test --prefix linux-native
npm run test:backend --prefix linux-native
npm run build:backend --prefix linux-native
npm run test:rpc --prefix linux-native
npm start --prefix linux-native
```

Electron 45 downloads its pinned runtime through the explicit setup command rather
than an npm postinstall hook. Asset preparation verifies the existing default Ruffle catalog and SWF pin. It
builds a generated copy of Vue with separately installed, matching frontend
dependencies into `linux-native/generated/shell`. The Windows frontend dependency
directory and `app/Resources/Shell` stay untouched. Downloaded and generated files
stay untracked.

```bash
# Graphical/headless native startup check; uses a disposable application profile.
xvfb-run -a linux-native/node_modules/.bin/electron linux-native --smoke-test
# Build the two native Linux release packages.
npm run pack:linux --prefix linux-native
```

Packages use the distinct `grimoire-exodus-native-preview` identity and are
written under `linux-native/release` as `grimoire-exodus_<version>-1_amd64.deb`
and `grimoire-exodus-<version>-1-x86_64.pkg.tar.zst`. They are the only Linux packages published
with the Windows ZIP and MSI. Checksums are attached as `SHA256SUMS.txt`. Sandboxing,
context isolation and browser security stay enabled. No `--no-sandbox` launch mode is provided.

The Ruffle frame permits JavaScript function compilation for the emulator's
synchronous ExternalInterface callbacks. This exception is scoped to the trusted
game document. The Vue shell retains its stricter content policy, neither frame
has Node access, and privileged operations pass through bounded allowlists.

See `docs/linux-native-plan.md` for the remaining compatibility work and
`docs/validation/linux-native-preview.md` for the native checks and their limits.
