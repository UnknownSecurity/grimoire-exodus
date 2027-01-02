# Same-version release refreshes

The updater checks a verified build manifest for a published release whose
numeric version matches the installed client. Stable refreshes use the normal
update channel; prereleases still require experimental updates to be enabled.
Different application content offers a refresh through the existing download,
SHA-256 verification, restart confirmation and updater flow. Matching content
remains installed. Releases without valid build metadata retain numeric-version
comparison.

For both stable releases and prereleases, the tagged workflow creates
`Grimoire-Exodus-Build-<version>.json` after packaging Windows. The manifest
contains the version, both Windows package digests and hashes for the main
executable, game bridge, plugin SDK and packaged Shell entry point. It is included
in the combined checksums and published beside the four application packages and
`SHA256SUMS.txt`. Promotion to stable retains the manifest. GitHub release status
does not change the manifest schema or numeric application version.
Only these fixed application files are read locally; account and bot data are
outside the comparison. Local development builds may differ from published builds.

Manifest downloads use the existing trusted-host boundary, a 16 KiB limit and the
GitHub asset SHA-256 digest. Both package digests must match the release metadata
before comparison. Missing metadata, invalid hashes and partially replaced release
assets do not authorize a refresh. No build receipt is written before installation;
the next check compares the files actually installed, avoiding repeated offers
after a successful refresh. Existing package-cache digest validation downloads
replacement packages when their bytes change. MSI already permits same-version
major upgrades; portable refreshes retain the existing preservation and rollback
behavior. A running bot still requires the existing restart confirmation.

Older clients need this updater installed once, either manually or through a
higher numeric version. Publishing metadata cannot change their version-only
comparison remotely. The earlier v1.10.0 implementation checked build metadata
only for prereleases; promoting that release to stable also requires those clients
to install this updated build once. No server metadata can retrofit the old
client's stable version comparison. Experimental updates are required only for
subsequent prerelease checks.

v1.10.1 supplies the higher-version upgrade path for earlier v1.10.0 clients.
Those clients can install v1.10.1 through the normal in-app stable update check
without manually reinstalling v1.10.0.

Validation covers stable and prerelease channel gating, unchanged and changed
content (including Shell-only changes),
missing files, malformed hashes, unsupported schema, wrong versions, package digest
mismatches and escaping file keys. The Settings UI covers an enabled same-version
refresh action. Actual MSI installation and authenticated gameplay are not part
of these synthetic checks.

Checks run: Debug and Release builds; UpdateService (both configurations),
UpdaterMerge, StartupDiagnostics, FlashActivation, ModernUiProtocol,
LegacyGbotCompatibility with repository bots, Legionnaire and client isolation;
27 frontend unit checks and 26 Home/Settings browser checks. The installer built
with the existing WiX ICE-validation fallback (exit 204), without local installation.
The pulled support-rendering smoke fixture now enters its initializing state
before emitting readiness, matching the real client lifecycle.
