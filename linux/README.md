# Historical Wine compatibility packages

These builds are no longer published. Official Linux releases use the
[native Debian/Ubuntu and Arch packages](../linux-native/README.md). The commands
below document the retained compatibility tooling for historical builds.

These Wine compatibility builds are beta. Separate [native Linux beta builds](../linux-native/README.md)
run without Wine and have their own package identity and feature limitations.

This package runs the Windows client through pinned, bundled Wine and native
Microsoft .NET Framework 4.8. These are Linux installation packages, not a native
Linux port. The legacy WinForms shell and ActiveX Flash bridge are retained;
WebView2 and the modern Windows shell are unavailable in this runtime.

For Debian and Ubuntu, prefer the `.deb`. For Arch, prefer `.pkg.tar.zst`.
Keep AppImage as the portable alternative. All three contain the same runtime,
client and repository Community Bot payload; no system Wine, multilib setup,
FUSE installation, or first-run download is required. Only x86_64 is supported.
An X11 display is required; Wayland desktops need XWayland.

## Install and run

For an older release that includes these packages, verify its published checksums
before installing. Then use one of:

```bash
# Debian / Ubuntu
sudo apt install ./grimoire-exodus_1.9.0-1_amd64.deb
# Arch
sudo pacman -U ./grimoire-exodus-1.9.0-1-x86_64.pkg.tar.zst
# Either installed package: application menu or terminal
grimoire-exodus

# Portable alternative
chmod +x Grimoire-Exodus-1.9.0-x86_64.AppImage
./Grimoire-Exodus-1.9.0-x86_64.AppImage
```

The first launch prepares an isolated .NET prefix offline and may take several
minutes (allow 10–20 minutes on a slower machine). Desktop notifications report
setup progress when `notify-send` is available. Setup failures stop before
launching the client; rerun to retry.
Concurrent launches serialize setup. Readiness checks verify the x86 .NET
release registry value before caching success; a Winetricks marker alone is
insufficient. The threshold follows [Microsoft’s version detection guidance](https://learn.microsoft.com/en-us/dotnet/framework/install/how-to-determine-which-versions-are-installed). Later launches reuse the prefix.

After .NET setup, the launcher installs both bundled Gecko components and
restores HTML browser registration. Native .NET setup can remove that
registration, leaving Home white even though the main window opens. Existing
prefixes are repaired on launch; failed browser setup stops before opening the
client and can be retried. A versioned readiness marker avoids reinstalling the
components on every launch, while missing HTML registration triggers repair.

Application state and the Wine prefix live under
`${XDG_DATA_HOME:-~/.local/share}/grimoire-exodus`. All formats share this state.
Package removal preserves it. In WSL, keep the data directory on the Linux
filesystem. Package-managed application files live under
`/opt/grimoire-exodus`; the AppImage remains read-only. Never run the client with
sudo. Update with a newly downloaded Linux package or replace the AppImage;
the in-client Windows updater is blocked for Linux packages.

## Build

From Windows, WSL supplies the packaging tools:

```powershell
# All three formats; isolated Release payload avoids active Windows builds
.\exodus.ps1 linux
# AppImage only (existing command retained)
.\exodus.ps1 appimage
```

Install Linux build dependencies in WSL or a Linux build host:

```bash
# Debian / Ubuntu build host
sudo apt install curl ca-certificates coreutils util-linux dpkg libarchive-tools zstd desktop-file-utils appstream
# From the repository root, after producing a clean Windows Release payload
bash linux/build-packages.sh .tools/linux-package-payload 1.9.0 dist all
# Or choose appimage, deb, or arch as the final argument
bash linux/build-appimage.sh .tools/linux-package-payload 1.9.0 dist
```

Downloads are SHA-256 pinned and cached in `.tools/linux-package-cache`.
Staging uses `/var/tmp` by default (override with `TMPDIR`) to avoid filling a
small memory-backed `/tmp` on WSL. Packages are completed before copying to the
output directory.
The builder shares one staging tree across formats and does not use a per-user
bot directory. Use a clean build output as input; never package a directory that
has been used to run the application or contains account data.

## Validation

```bash
sudo apt install shellcheck xvfb xauth desktop-file-utils
shellcheck linux/*.sh linux/AppRun linux/tests/*.sh
bash linux/tests/test-launcher.sh

dist/Grimoire-Exodus-1.9.0-x86_64.AppImage --exodus-smoke-test
# Use an empty disposable data directory, not an existing account prefix.
test_data="$(mktemp -d)"
XDG_DATA_HOME="$test_data" timeout 30m xvfb-run -a \
  dist/Grimoire-Exodus-1.9.0-x86_64.AppImage --exodus-bootstrap-test
# After installing either distro package, test its actual entry point too:
XDG_DATA_HOME="$test_data" grimoire-exodus --exodus-smoke-test
XDG_DATA_HOME="$test_data" timeout 2m xvfb-run -a \
  grimoire-exodus --exodus-bootstrap-test
rm -rf -- "$test_data"
```

The smoke check verifies packaged Wine and required files. The bootstrap check
verifies .NET installation and prefix reuse; neither proves game login, Flash
rendering, network connectivity, bot execution, or account-vault behavior.
Tagged CI builds all formats, installs and bootstraps packages, runs
WinForms/ActiveX and GBot probes, and uninstalls packages in Debian 12 and Arch
containers before publication. Those jobs gate future tagged releases. Local
checks include Ubuntu WSL and a temporary Arch chroot; neither substitutes for
live desktop gameplay testing. See the
[local validation record](../docs/validation/linux-packages.md) for completed
checks and outstanding runtime coverage.

## Native Linux direction

Changing the package format cannot remove Windows runtime dependencies. A true
native port needs a cross-platform host for the existing Vue UI, a Linux-capable
game renderer and socket adapter, a platform-neutral game/automation boundary,
and replacements for Windows account protection, paths, dialogs, and updater.
The current `IFlashBridge` still exposes WinForms and ActiveX types; even the
Ruffle implementation uses WebView2. Port those boundaries in stages while
preserving synchronous game calls, per-client cancellation, safe GBot binding,
and the legacy `Grimoire` serialization identity. Do not advertise native or
feature parity until gameplay and repository GBot execution pass on Linux.
