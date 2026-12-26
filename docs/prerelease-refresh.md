# Same-version prerelease refreshes

Current releases publish only ZIP, MSI, native DEB and native Arch packages.
They do not attach a build manifest, so same-version rebuilds require a manual
download. The optional manifest support below remains compatible with older
prereleases; a missing manifest never authorizes an automatic refresh.

With experimental updates enabled, the updater checks a verified build manifest
for a published prerelease whose numeric version matches the installed client.
Different application content offers a refresh through the existing download,
SHA-256 verification, restart confirmation and updater flow. Matching content
remains installed. Stable releases retain numeric-version comparison.

The earlier tagged workflow created `Grimoire-Exodus-Build-<version>.json` after packaging
Windows. It contains the version, both Windows package digests and hashes for the
main executable, game bridge, plugin SDK and packaged Shell entry point. The
manifest was included in the combined checksums and published beside the packages.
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
comparison remotely. Enable experimental updates for subsequent prerelease checks.

Validation covers unchanged and changed content (including Shell-only changes),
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
